using System.Collections.Frozen;
using System.Globalization;
using System.Net.Sockets;
using BatchPagos.Models;
using BatchPagos.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace BatchPagos.Data;

public sealed class TransactionRepository : ITransactionRepository
{
    public const string PersistenceErrorReason = "ERROR_PERSISTENCIA";

    private const string CatalogSql = "SELECT customer_id, status FROM customers WHERE \"IsDeleted\" = FALSE";

    private const string InsertProcessedSql =
        "INSERT INTO processed_transactions " +
        "(transaction_id, batch_date, customer_id, amount, currency, commission, customer_status, processed_at, \"CreatedBy\") " +
        "VALUES (@transaction_id, @batch_date, @customer_id, @amount, @currency, @commission, @customer_status, @processed_at, @created_by) " +
        "ON CONFLICT (transaction_id, batch_date) DO NOTHING";

    private const string InsertFailedSql =
        "INSERT INTO failed_transactions " +
        "(transaction_id, batch_date, line_number, reason, correlation_id, \"CreatedBy\") " +
        "VALUES (@transaction_id, @batch_date, @line_number, @reason, @correlation_id, @created_by)";

    private const string CreatedBy = "BatchPagos";
    private static readonly TimeSpan BaseDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(10);

    private readonly NpgsqlDataSource _dataSource;
    private readonly BatchOptions _options;
    private readonly ILogger<TransactionRepository> _logger;

    public TransactionRepository(
        NpgsqlDataSource dataSource,
        IOptions<BatchOptions> options,
        ILogger<TransactionRepository> logger)
    {
        _dataSource = dataSource;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<FrozenDictionary<string, string>> LoadCustomerCatalogAsync(CancellationToken cancellationToken = default)
    {
        return await ExecuteWithRetryAsync(async ct =>
        {
            await using var cmd = _dataSource.CreateCommand(CatalogSql);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                map[reader.GetString(0)] = reader.GetString(1);
            return map.ToFrozenDictionary(StringComparer.Ordinal);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> PersistBatchAsync(
        IReadOnlyCollection<ProcessedTransaction> batch,
        string batchDate,
        CancellationToken cancellationToken = default)
    {
        if (batch.Count == 0) return true;
        var date = ParseBatchDate(batchDate);

        try
        {
            await ExecuteWithRetryAsync<object?>(async ct =>
            {
                await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
                await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
                try
                {
                    await using var dbBatch = new NpgsqlBatch(conn, tx);
                    foreach (var t in batch)
                    {
                        var cmd = new NpgsqlBatchCommand(InsertProcessedSql);
                        cmd.Parameters.Add(new NpgsqlParameter<string>("transaction_id", NpgsqlDbType.Varchar) { TypedValue = t.TransactionId });
                        cmd.Parameters.Add(new NpgsqlParameter<DateOnly>("batch_date", NpgsqlDbType.Date) { TypedValue = date });
                        cmd.Parameters.Add(new NpgsqlParameter<string>("customer_id", NpgsqlDbType.Varchar) { TypedValue = t.CustomerId });
                        cmd.Parameters.Add(new NpgsqlParameter<decimal>("amount", NpgsqlDbType.Numeric) { TypedValue = t.Amount });
                        cmd.Parameters.Add(new NpgsqlParameter<string>("currency", NpgsqlDbType.Char) { TypedValue = t.Currency });
                        cmd.Parameters.Add(new NpgsqlParameter<decimal>("commission", NpgsqlDbType.Numeric) { TypedValue = t.Commission });
                        cmd.Parameters.Add(new NpgsqlParameter<string>("customer_status", NpgsqlDbType.Varchar) { TypedValue = t.CustomerStatus });
                        cmd.Parameters.Add(new NpgsqlParameter<DateTime>("processed_at", NpgsqlDbType.TimestampTz)
                        {
                            TypedValue = DateTime.SpecifyKind(t.Timestamp, DateTimeKind.Utc)
                        });
                        cmd.Parameters.Add(new NpgsqlParameter<string>("created_by", NpgsqlDbType.Varchar) { TypedValue = CreatedBy });
                        dbBatch.BatchCommands.Add(cmd);
                    }
                    await dbBatch.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    await tx.CommitAsync(ct).ConfigureAwait(false);
                }
                catch
                {
                    // Revertir sin token de cancelacion para no dejar la transaccion abierta.
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
                return null;
            }, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex,
                "Fallo la persistencia del lote {BatchDate} con {Count} registros; se envia a failed_transactions",
                batchDate, batch.Count);

            var failures = batch
                .Select(t => new FailedTransaction(t.TransactionId, batchDate, null, PersistenceErrorReason, Guid.Empty))
                .ToArray();
            await RecordFailuresAsync(failures, cancellationToken).ConfigureAwait(false);
            return false;
        }
    }

    public async Task RecordFailuresAsync(
        IReadOnlyCollection<FailedTransaction> failures,
        CancellationToken cancellationToken = default)
    {
        if (failures.Count == 0) return;

        await ExecuteWithRetryAsync<object?>(async ct =>
        {
            await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            try
            {
                await using var dbBatch = new NpgsqlBatch(conn, tx);
                foreach (var f in failures)
                {
                    var cmd = new NpgsqlBatchCommand(InsertFailedSql);
                    cmd.Parameters.Add(new NpgsqlParameter<string?>("transaction_id", NpgsqlDbType.Varchar) { TypedValue = f.TransactionId });
                    cmd.Parameters.Add(new NpgsqlParameter<DateOnly>("batch_date", NpgsqlDbType.Date) { TypedValue = ParseBatchDate(f.BatchDate) });
                    cmd.Parameters.Add(new NpgsqlParameter<int>("line_number", NpgsqlDbType.Integer) { TypedValue = f.LineNumber ?? 0 });
                    cmd.Parameters.Add(new NpgsqlParameter<string>("reason", NpgsqlDbType.Varchar) { TypedValue = f.Reason });
                    cmd.Parameters.Add(new NpgsqlParameter<string>("correlation_id", NpgsqlDbType.Varchar)
                    {
                        TypedValue = f.CorrelationId.ToString()
                    });
                    cmd.Parameters.Add(new NpgsqlParameter<string>("created_by", NpgsqlDbType.Varchar) { TypedValue = CreatedBy });
                    dbBatch.BatchCommands.Add(cmd);
                }
                await dbBatch.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            return null;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static DateOnly ParseBatchDate(string batchDate) =>
        DateOnly.ParseExact(batchDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Reintenta errores transitorios con Exponential Backoff + Full Jitter.</summary>
    private async Task<T> ExecuteWithRetryAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        var maxRetries = Math.Max(0, _options.MaxRetryAttempts);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await operation(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < maxRetries && IsTransient(ex) && !ct.IsCancellationRequested)
            {
                var ceiling = Math.Min(MaxDelay.TotalMilliseconds, BaseDelay.TotalMilliseconds * Math.Pow(2, attempt));
                var delay = TimeSpan.FromMilliseconds(Random.Shared.NextDouble() * ceiling);
                _logger.LogWarning(ex,
                    "Error transitorio de PostgreSQL; reintento {Attempt} de {MaxRetries} en {DelayMs} ms",
                    attempt + 1, maxRetries, (int)delay.TotalMilliseconds);
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
        }
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        NpgsqlException { IsTransient: true } => true,
        NpgsqlException { InnerException: SocketException or IOException or TimeoutException } => true,
        SocketException => true,
        TimeoutException => true,
        _ => false
    };
}
