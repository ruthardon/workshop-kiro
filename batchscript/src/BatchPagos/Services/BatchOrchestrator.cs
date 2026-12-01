using System.Collections.Frozen;
using System.Diagnostics;
using BatchPagos.Data;
using BatchPagos.Models;
using BatchPagos.Notifications;
using BatchPagos.Options;
using BatchPagos.Validation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BatchPagos.Services;

/// <summary>Coordina lectura, validación, enriquecimiento, persistencia y notificación del batch.</summary>
public interface IBatchOrchestrator
{
    /// <summary>
    /// Ejecuta el batch completo. Lanza <see cref="BatchInputException"/> si el archivo de entrada
    /// no puede abrirse (el host debe terminar con código distinto de cero).
    /// </summary>
    Task<ExecutionSummary> RunAsync(CancellationToken cancellationToken = default);
}

public sealed class BatchOrchestrator : IBatchOrchestrator
{
    public const string StatusOk = "OK";
    public const string StatusCancelado = "CANCELADO";
    public const string StatusDetenidoPorUmbral = "DETENIDO_POR_UMBRAL_ERRORES";

    private const string ErrorProcesamiento = "ERROR_PROCESAMIENTO";
    private const int ProgressInterval = 1000;
    private const int MinSampleForThreshold = 100;
    private static readonly TimeSpan ShutdownGrace = TimeSpan.FromSeconds(25);

    private readonly ITransactionReader _reader;
    private readonly ITransactionValidator _validator;
    private readonly ICommissionCalculator _commission;
    private readonly ITransactionRepository _repository;
    private readonly IWebhookNotifier _notifier;
    private readonly BatchOptions _options;
    private readonly ILogger<BatchOrchestrator> _logger;

    public BatchOrchestrator(
        ITransactionReader reader,
        ITransactionValidator validator,
        ICommissionCalculator commission,
        ITransactionRepository repository,
        IWebhookNotifier notifier,
        IOptions<BatchOptions> options,
        ILogger<BatchOrchestrator> logger)
    {
        _reader = reader;
        _validator = validator;
        _commission = commission;
        _repository = repository;
        _notifier = notifier;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ExecutionSummary> RunAsync(CancellationToken cancellationToken = default)
    {
        var correlationId = Guid.NewGuid();
        var stopwatch = Stopwatch.StartNew();

        using var scope = _logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });

        var maxParallelism = _options.EffectiveMaxDegreeOfParallelism;
        _logger.LogInformation(
            "Iniciando batch. CsvPath={CsvPath} BatchDate={BatchDate} ChunkSize={ChunkSize} " +
            "MaxDegreeOfParallelism={MaxDegreeOfParallelism} ChannelCapacity={ChannelCapacity} " +
            "MaxRetryAttempts={MaxRetryAttempts} HttpTimeoutSeconds={HttpTimeoutSeconds} MaxErrorPercent={MaxErrorPercent}",
            _options.CsvPath, _options.BatchDate, _options.ChunkSize, maxParallelism,
            _options.ChannelCapacity, _options.MaxRetryAttempts, _options.HttpTimeoutSeconds, _options.MaxErrorPercent);

        // Token interno: se cancela por cancelación externa o por superar el umbral de errores.
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Token de cierre de lote: no se cancela con la señal externa; solo tras el período de gracia (< 30 s).
        using var flushCts = new CancellationTokenSource();
        using var graceRegistration = cancellationToken.Register(() => flushCts.CancelAfter(ShutdownGrace));

        var state = new RunState(correlationId);

        try
        {
            // Precarga única del Catalogo_Clientes (sin consultas por fila).
            var catalog = await _repository.LoadCustomerCatalogAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Catalogo_Clientes precargado. Clientes={CustomerCount}", catalog.Count);

            var channel = TransactionReader.CreateChannel(_options.ChannelCapacity);
            var producer = ProduceAsync(channel, runCts.Token);

            try
            {
                await Parallel.ForEachAsync(
                    channel.Reader.ReadAllAsync(runCts.Token),
                    new ParallelOptions { MaxDegreeOfParallelism = maxParallelism, CancellationToken = runCts.Token },
                    (line, _) => ProcessLineAsync(line, catalog, state, runCts, flushCts.Token))
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (runCts.IsCancellationRequested)
            {
                _logger.LogWarning("Lectura detenida. Motivo={Motivo}",
                    state.ThresholdExceeded ? "UMBRAL_ERRORES" : "CANCELACION");
            }

            try
            {
                await producer.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (runCts.IsCancellationRequested)
            {
                // El productor se detuvo por cancelación solicitada; ya registrada arriba.
            }

            // Cierra completamente el lote en curso (y fallos pendientes) antes de resumir.
            await FlushBatchAsync(state, flushCts.Token).ConfigureAwait(false);
            await FlushFailuresAsync(state, flushCts.Token, force: true).ConfigureAwait(false);
        }
        catch (BatchInputException ex)
        {
            _logger.LogError(ex, "Falla de entrada del batch. Path={CsvPath}", ex.Path);
            throw;
        }

        stopwatch.Stop();

        var status = cancellationToken.IsCancellationRequested ? StatusCancelado
            : state.ThresholdExceeded || ExceedsThreshold(state, enforceMinSample: false) ? StatusDetenidoPorUmbral
            : StatusOk;

        var read = state.Read;
        var elapsed = stopwatch.Elapsed;
        var summary = new ExecutionSummary(
            correlationId,
            _options.BatchDate,
            read,
            state.Processed,
            state.Rejected,
            state.Failed,
            elapsed,
            elapsed.TotalSeconds > 0 ? read / elapsed.TotalSeconds : read,
            Process.GetCurrentProcess().PeakWorkingSet64,
            status);

        _logger.LogInformation(
            "Resumen_Ejecucion. Status={Status} BatchDate={BatchDate} Read={Read} Processed={Processed} " +
            "Rejected={Rejected} Failed={Failed} ElapsedSeconds={ElapsedSeconds:F2} " +
            "ThroughputPerSecond={ThroughputPerSecond:F1} PeakMemoryBytes={PeakMemoryBytes}",
            summary.Status, summary.BatchDate, summary.Read, summary.Processed, summary.Rejected,
            summary.Failed, summary.Elapsed.TotalSeconds, summary.ThroughputPerSecond, summary.PeakMemoryBytes);

        if (status == StatusDetenidoPorUmbral)
        {
            _logger.LogError(
                "Ejecución detenida: se superó MaxErrorPercent={MaxErrorPercent} (Rechazadas+Fallidas={Errors} de {Read})",
                _options.MaxErrorPercent, summary.Rejected + summary.Failed, summary.Read);
        }

        return summary;
    }

    private async Task ProduceAsync(
        System.Threading.Channels.Channel<ParsedLine> channel, CancellationToken ct)
    {
        // El lector publica en el canal y completa el writer en su bloque finally.
        await foreach (var _ in _reader.ReadAsync(_options.CsvPath, channel.Writer, ct).ConfigureAwait(false))
        {
        }
    }

    private async ValueTask ProcessLineAsync(
        ParsedLine line,
        FrozenDictionary<string, string> catalog,
        RunState state,
        CancellationTokenSource runCts,
        CancellationToken flushToken)
    {
        var read = Interlocked.Increment(ref state.ReadCount);
        if (read % ProgressInterval == 0)
        {
            _logger.LogInformation(
                "Progreso. Read={Read} Processed={Processed} Rejected={Rejected} Failed={Failed}",
                read, state.Processed, state.Rejected, state.Failed);
        }

        switch (line)
        {
            case LineaInvalida invalida:
                Interlocked.Increment(ref state.RejectedCount);
                _logger.LogWarning("Línea inválida. LineNumber={LineNumber} Motivo={Motivo}",
                    invalida.LineNumber, invalida.Motivo);
                EnqueueFailure(state, new FailedTransaction(
                    $"LINEA-{invalida.LineNumber}", _options.BatchDate, invalida.LineNumber,
                    invalida.Motivo, state.CorrelationId));
                break;

            case TransaccionLeida leida:
                await ProcessTransactionAsync(leida, catalog, state, flushToken).ConfigureAwait(false);
                break;

            default:
                Interlocked.Increment(ref state.FailedCount);
                _logger.LogError("Tipo de línea no soportado. Tipo={Tipo}", line.GetType().Name);
                EnqueueFailure(state, new FailedTransaction(
                    "DESCONOCIDO", _options.BatchDate, null, ErrorProcesamiento, state.CorrelationId));
                break;
        }

        await FlushFailuresAsync(state, flushToken, force: false).ConfigureAwait(false);

        if (!state.ThresholdExceeded && ExceedsThreshold(state, enforceMinSample: true))
        {
            state.ThresholdExceeded = true;
            _logger.LogError("Umbral de errores superado. MaxErrorPercent={MaxErrorPercent}; se detiene la lectura",
                _options.MaxErrorPercent);
            runCts.Cancel();
        }
    }

    private async ValueTask ProcessTransactionAsync(
        TransaccionLeida leida,
        FrozenDictionary<string, string> catalog,
        RunState state,
        CancellationToken flushToken)
    {
        var t = leida.Transaccion;
        try
        {
            var validation = _validator.Validate(t);
            if (!validation.EsValida)
            {
                RejectTransaction(state, leida, validation.Motivo ?? TransactionValidator.CamposObligatorios);
                return;
            }

            var customer = CustomerStatusResolver.Resolve(catalog, t.CustomerId);
            if (customer.IsRejected)
            {
                RejectTransaction(state, leida, customer.RejectionReason!);
                return;
            }

            var processed = new ProcessedTransaction(
                t.TransactionId, t.CustomerId, t.Amount, t.Currency,
                _commission.Calculate(t.Amount, customer.Status), customer.Status, t.Timestamp);

            List<ProcessedTransaction>? ready = null;
            lock (state.BatchLock)
            {
                state.Batch.Add(processed);
                if (state.Batch.Count >= _options.ChunkSize)
                {
                    ready = state.Batch;
                    state.Batch = new List<ProcessedTransaction>(_options.ChunkSize);
                }
            }

            if (ready is not null)
                await PersistAndNotifyAsync(ready, state, flushToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Interlocked.Increment(ref state.FailedCount);
            _logger.LogError(ex,
                "Error procesando transacción. TransactionId={TransactionId} LineNumber={LineNumber}",
                t.TransactionId, leida.LineNumber);
            EnqueueFailure(state, new FailedTransaction(
                t.TransactionId, _options.BatchDate, leida.LineNumber, ErrorProcesamiento, state.CorrelationId));
        }
    }

    private void RejectTransaction(RunState state, TransaccionLeida leida, string reason)
    {
        Interlocked.Increment(ref state.RejectedCount);
        _logger.LogInformation(
            "Transacción rechazada. TransactionId={TransactionId} CustomerId={CustomerId} LineNumber={LineNumber} Motivo={Motivo}",
            leida.Transaccion.TransactionId, leida.Transaccion.CustomerId, leida.LineNumber, reason);
        EnqueueFailure(state, new FailedTransaction(
            leida.Transaccion.TransactionId, _options.BatchDate, leida.LineNumber, reason, state.CorrelationId));
    }

    private async Task FlushBatchAsync(RunState state, CancellationToken flushToken)
    {
        List<ProcessedTransaction> ready;
        lock (state.BatchLock)
        {
            if (state.Batch.Count == 0) return;
            ready = state.Batch;
            state.Batch = new List<ProcessedTransaction>(_options.ChunkSize);
        }
        await PersistAndNotifyAsync(ready, state, flushToken).ConfigureAwait(false);
    }

    /// <summary>Persiste el lote en una transacción de BD y, solo después de confirmarla, lo notifica.</summary>
    private async Task PersistAndNotifyAsync(
        List<ProcessedTransaction> batch, RunState state, CancellationToken flushToken)
    {
        var persisted = await _repository.PersistBatchAsync(batch, _options.BatchDate, flushToken).ConfigureAwait(false);
        if (!persisted)
        {
            // El repositorio ya registró las filas en failed_transactions (ERROR_PERSISTENCIA): no se cuenta
            // como procesado ni se notifica.
            Interlocked.Add(ref state.FailedCount, batch.Count);
            _logger.LogError("Lote no persistido; no se notifica. Registros={Count} Motivo={Motivo}",
                batch.Count, TransactionRepository.PersistenceErrorReason);
            return;
        }
        Interlocked.Add(ref state.ProcessedCount, batch.Count);

        try
        {
            await _notifier.NotifyBatchAsync(batch, state.CorrelationId, flushToken).ConfigureAwait(false);
        }
        catch (WebhookNotificationException ex)
        {
            _logger.LogError(ex, "Falló la notificación del lote. Registros={Count} Motivo={Motivo}",
                ex.FailedTransactionIds.Count, WebhookNotificationException.Reason);
            MoveToFailed(state, ex.FailedTransactionIds, batch, WebhookNotificationException.Reason);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error inesperado notificando el lote. Registros={Count}", batch.Count);
            MoveToFailed(state, batch.Select(b => b.TransactionId).ToArray(), batch, WebhookNotificationException.Reason);
        }
    }

    private void MoveToFailed(
        RunState state, IReadOnlyList<string> ids, List<ProcessedTransaction> batch, string reason)
    {
        // Solo se reclasifican ids pertenecientes al lote, para conservar el invariante del resumen.
        var inBatch = new HashSet<string>(batch.Select(b => b.TransactionId), StringComparer.Ordinal);
        var moved = 0;
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if (!inBatch.Contains(id)) continue;
            moved++;
            EnqueueFailure(state, new FailedTransaction(id, _options.BatchDate, null, reason, state.CorrelationId));
        }
        Interlocked.Add(ref state.ProcessedCount, -moved);
        Interlocked.Add(ref state.FailedCount, moved);
    }

    private static void EnqueueFailure(RunState state, FailedTransaction failure)
    {
        lock (state.FailureLock)
        {
            state.Failures.Add(failure);
        }
    }

    private async Task FlushFailuresAsync(RunState state, CancellationToken flushToken, bool force)
    {
        List<FailedTransaction> toWrite;
        lock (state.FailureLock)
        {
            if (state.Failures.Count == 0 || (!force && state.Failures.Count < _options.ChunkSize)) return;
            toWrite = state.Failures;
            state.Failures = new List<FailedTransaction>(_options.ChunkSize);
        }
        await _repository.RecordFailuresAsync(toWrite, flushToken).ConfigureAwait(false);
    }

    private bool ExceedsThreshold(RunState state, bool enforceMinSample)
    {
        var read = state.Read;
        if (read == 0 || (enforceMinSample && read < MinSampleForThreshold)) return false;
        var errors = state.Rejected + state.Failed;
        return errors * 100.0 / read > _options.MaxErrorPercent;
    }

    private sealed class RunState
    {
        public RunState(Guid correlationId) => CorrelationId = correlationId;

        public Guid CorrelationId { get; }

        public int ReadCount;
        public int ProcessedCount;
        public int RejectedCount;
        public int FailedCount;

        public int Read => Volatile.Read(ref ReadCount);
        public int Processed => Volatile.Read(ref ProcessedCount);
        public int Rejected => Volatile.Read(ref RejectedCount);
        public int Failed => Volatile.Read(ref FailedCount);

        public volatile bool ThresholdExceeded;

        public readonly object BatchLock = new();
        public List<ProcessedTransaction> Batch = new();

        public readonly object FailureLock = new();
        public List<FailedTransaction> Failures = new();
    }
}
