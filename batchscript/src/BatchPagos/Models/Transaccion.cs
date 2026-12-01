namespace BatchPagos.Models;

/// <summary>Transacción leída del Archivo_Transacciones. Timestamp en UTC.</summary>
public sealed record Transaccion(
    string TransactionId,
    string CustomerId,
    decimal Amount,
    string Currency,
    DateTime Timestamp,
    string Merchant);
