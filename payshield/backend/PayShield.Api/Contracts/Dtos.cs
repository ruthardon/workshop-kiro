namespace PayShield.Api.Contracts;

// DTOs inmutables. Ninguno expone PAN completo ni PanHash: solo MaskedPan (6 primeros + 4 últimos).

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long TotalCount);

/// <param name="RejectionRate">Proporción entre 0 y 1: rechazos pendientes / (aprobadas + rechazos pendientes).</param>
public sealed record DashboardKpisDto(
    decimal TotalSettledVolume,
    decimal CommissionsRetained,
    decimal RejectionRate,
    int ActiveMerchants);

public sealed record MerchantDto(
    long MerchantId,
    string BusinessName,
    string TaxId,
    decimal CommissionRate,
    string Status,
    decimal MaxDailyLimit,
    decimal TodayVolume);

public sealed record BatchDto(
    long BatchId,
    DateTime BatchDate,
    int TotalTransactions,
    decimal TotalGrossAmount,
    decimal TotalCommissionAmount,
    string Status);

public sealed record TransactionDto(
    long TransactionId,
    long BatchId,
    long MerchantId,
    string MerchantName,
    string MaskedPan,
    decimal GrossAmount,
    decimal CommissionAmount,
    decimal NetAmount,
    string Currency,
    DateTime ProcessedAt);

public sealed record FailedTransactionDto(
    long FailedId,
    long BatchId,
    string BatchStatus,
    long MerchantId,
    string MerchantName,
    string MaskedPan,
    decimal AttemptedAmount,
    string Currency,
    string ErrorCode,
    string ErrorDetail,
    int RetryCount,
    DateTime CreatedAt);

/// <param name="Succeeded">true si la transacción se movió a transactions.</param>
/// <param name="TransactionId">Id de la transacción creada cuando Succeeded es true.</param>
public sealed record RetryResultDto(
    long FailedId,
    bool Succeeded,
    string Message,
    long? TransactionId,
    int RetryCount,
    string ErrorCode,
    string ErrorDetail);

// Parámetros de consulta (query string).
public sealed record BatchListQuery(DateOnly? From, DateOnly? To, string? Status, int Page = 1, int PageSize = 20);

public sealed record TransactionListQuery(
    long? MerchantId,
    long? BatchId,
    string? PanHash,
    string? MaskedPan,
    int Page = 1,
    int PageSize = 20);

public sealed record FailedListQuery(long? BatchId, int Page = 1, int PageSize = 50);
