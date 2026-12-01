namespace BatchPagos.Models;

public sealed record FailedTransaction(
    string TransactionId,
    string BatchDate,
    int? LineNumber,
    string Reason,
    Guid CorrelationId);
