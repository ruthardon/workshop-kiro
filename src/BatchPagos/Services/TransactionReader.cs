using System.Runtime.CompilerServices;
using System.Threading.Channels;
using BatchPagos.Models;
using BatchPagos.Parsing;
using Microsoft.Extensions.Logging;

namespace BatchPagos.Services;

/// <summary>Falla controlada de entrada (archivo ausente o ilegible). El host debe terminar con código distinto de cero.</summary>
public sealed class BatchInputException : Exception
{
    public string Path { get; }

    public BatchInputException(string path, string message, Exception? inner = null)
        : base(message, inner)
    {
        Path = path;
    }
}

/// <summary>Lector_Streaming: lee el CSV por flujo y publica en un canal acotado.</summary>
public interface ITransactionReader
{
    /// <summary>
    /// Lee el archivo línea por línea, publica cada <see cref="ParsedLine"/> en <paramref name="writer"/>
    /// (espera asíncrona si el canal está lleno) y la emite al llamador. Completa el canal al terminar.
    /// </summary>
    IAsyncEnumerable<ParsedLine> ReadAsync(
        string csvPath,
        ChannelWriter<ParsedLine> writer,
        CancellationToken cancellationToken = default);
}

public sealed class TransactionReader : ITransactionReader
{
    private readonly ITransactionParser _parser;
    private readonly ILogger<TransactionReader> _logger;

    public TransactionReader(ITransactionParser parser, ILogger<TransactionReader> logger)
    {
        _parser = parser;
        _logger = logger;
    }

    /// <summary>Crea el canal acotado con <see cref="BoundedChannelFullMode.Wait"/> (Requirement 1.4).</summary>
    public static Channel<ParsedLine> CreateChannel(int capacity) =>
        Channel.CreateBounded<ParsedLine>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = false,
        });

    public async IAsyncEnumerable<ParsedLine> ReadAsync(
        string csvPath,
        ChannelWriter<ParsedLine> writer,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        StreamReader? reader = null;
        try
        {
            try
            {
                // El CorrelationId llega por el scope de logging abierto por el orquestador.
                reader = new StreamReader(
                    new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                        bufferSize: 4096, useAsync: true));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _logger.LogError(ex, "No se pudo abrir el archivo de transacciones. Path={CsvPath}", csvPath);
                throw new BatchInputException(csvPath, $"No se pudo abrir el archivo de transacciones: {csvPath}", ex);
            }

            var lineNumber = 0;
            string? line;
            while ((line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) is not null)
            {
                lineNumber++;
                if (lineNumber == 1 && TransactionParser.IsHeader(line))
                    continue;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var parsed = _parser.Parse(line, lineNumber);
                await writer.WriteAsync(parsed, cancellationToken).ConfigureAwait(false);
                yield return parsed;
            }
        }
        finally
        {
            reader?.Dispose();
            // Se completa siempre (fin de archivo, error o cancelación) para que los consumidores terminen.
            writer.TryComplete();
        }
    }
}
