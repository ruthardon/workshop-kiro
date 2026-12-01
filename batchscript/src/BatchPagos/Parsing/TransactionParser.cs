using System.Globalization;
using System.Text.RegularExpressions;
using BatchPagos.Models;
using Microsoft.Extensions.Logging;
namespace BatchPagos.Parsing;

public sealed partial class TransactionParser : ITransactionParser
{
    public const string HeaderLine = "transaction_id,customer_id,amount,currency,timestamp,merchant";
    public const int ExpectedColumns = 6;

    public const string ColumnasInvalidas = "COLUMNAS_INVALIDAS";
    public const string MontoNoNumerico = "MONTO_NO_NUMERICO";
    public const string TimestampInvalido = "TIMESTAMP_INVALIDO";
    public const string DatoTarjetaRechazado = "DATO_TARJETA_RECHAZADO";

    private static readonly string[] IsoFormats =
    {
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mmK",
    };

    private static readonly string[] ColumnNames =
        { "transaction_id", "customer_id", "amount", "currency", "timestamp", "merchant" };

    // PAN: 13 a 19 dígitos, con separadores opcionales (espacio o guion).
    [GeneratedRegex(@"^\d(?:[ -]?\d){12,18}$")]
    private static partial Regex PanPattern();

    // SAD: datos de pista magnética (track 1/2) o CVV/CVC/CID/PIN etiquetados.
    [GeneratedRegex(@"^%?B\d{13,19}\^|^;?\d{13,19}=|\b(cvv2?|cvc2?|cid|pin|pin_?block)\s*[:=]", RegexOptions.IgnoreCase)]
    private static partial Regex SadPattern();

    private readonly ILogger<TransactionParser> _logger;

    public TransactionParser(ILogger<TransactionParser> logger)
    {
        _logger = logger;
    }

    /// <summary>Indica si la línea es el encabezado del archivo (el lector la omite, Requirement 2.7).</summary>
    public static bool IsHeader(string rawLine) =>
        string.Equals(rawLine?.Trim(), HeaderLine, StringComparison.OrdinalIgnoreCase);

    public ParsedLine Parse(string rawLine, int lineNumber)
    {
        if (rawLine is null)
            return new LineaInvalida(lineNumber, ColumnasInvalidas);

        var columns = rawLine.Split(',');
        if (columns.Length != ExpectedColumns)
            return new LineaInvalida(lineNumber, $"{ColumnasInvalidas}: se esperaban {ExpectedColumns} columnas y se encontraron {columns.Length}");

        for (var i = 0; i < columns.Length; i++)
        {
            if (LooksLikeCardData(columns[i]))
            {
                // Evento de seguridad: solo número de línea y nombre de columna, nunca el valor.
                _logger.LogWarning(
                    "SecurityEvent {Event} LineNumber={LineNumber} Column={Column}",
                    "CARD_DATA_IN_FILE", lineNumber, ColumnNames[i]);
                return new LineaInvalida(lineNumber, $"{DatoTarjetaRechazado}: columna {ColumnNames[i]}");
            }
        }

        if (!decimal.TryParse(columns[2].Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var amount))
            return new LineaInvalida(lineNumber, $"{MontoNoNumerico}: columna amount");

        if (!DateTime.TryParseExact(columns[4].Trim(), IsoFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var timestamp))
            return new LineaInvalida(lineNumber, $"{TimestampInvalido}: columna timestamp");

        return new TransaccionLeida(lineNumber, new Transaccion(
            columns[0].Trim(),
            columns[1].Trim(),
            amount,
            columns[3].Trim(),
            timestamp,
            columns[5].Trim()));
    }

    public string Format(Transaccion t) => string.Join(',',
        t.TransactionId,
        t.CustomerId,
        t.Amount.ToString(CultureInfo.InvariantCulture),
        t.Currency,
        t.Timestamp.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture),
        t.Merchant);

    private static bool LooksLikeCardData(string column)
    {
        var value = column.Trim();
        return PanPattern().IsMatch(value) || SadPattern().IsMatch(value);
    }
}
