namespace PayShield.Api.Models;

// Filas internas leídas con Dapper. No salen por la API.

internal sealed record BatchLockRow(long BatchId, string Status);

internal sealed record MerchantRow(long MerchantId, string Status, decimal CommissionRate, decimal MaxDailyLimit);

internal sealed record FailedRow(
    long FailedId,
    long BatchId,
    long MerchantId,
    string PanHash,
    string MaskedPan,
    decimal AttemptedAmount,
    string Currency,
    string ErrorCode,
    int RetryCount,
    bool IsResolved);

internal sealed record NewTransaction(
    long BatchId,
    long MerchantId,
    string MaskedPan,
    string PanHash,
    decimal GrossAmount,
    decimal CommissionAmount,
    decimal NetAmount,
    string Currency,
    DateTime ProcessedAt,
    string IdempotencyKey);

internal sealed record AuditEntry(string EntityName, string EntityId, string Action);

internal sealed record KpiRow(decimal SettledVolume, decimal Commissions, long ApprovedCount, long PendingRejections, int ActiveMerchants);
