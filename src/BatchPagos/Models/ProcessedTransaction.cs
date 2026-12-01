namespace BatchPagos.Models;

public sealed record ProcessedTransaction(
    string TransactionId,
    string CustomerId,
    decimal Amount,
    string Currency,
    decimal Commission,
    string CustomerStatus,
    DateTime Timestamp);
