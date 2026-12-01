using PayShield.Api.Contracts;
using PayShield.Api.Data;
using PayShield.Api.Infrastructure;
using PayShield.Api.Repositories;

namespace PayShield.Api.Services;

public interface IDashboardService
{
    Task<DashboardKpisDto> GetKpisAsync(CancellationToken cancellationToken = default);
}

internal sealed class DashboardService(IDashboardRepository repository, ILogger<DashboardService> logger)
    : IDashboardService
{
    public async Task<DashboardKpisDto> GetKpisAsync(CancellationToken cancellationToken = default)
    {
        var kpis = await repository.GetKpisAsync(cancellationToken);
        logger.LogInformation("KPIs consultados: {ActiveMerchants} comercios activos", kpis.ActiveMerchants);
        return kpis;
    }
}

public interface IMerchantService
{
    Task<IReadOnlyList<MerchantDto>> ListActiveAsync(CancellationToken cancellationToken = default);
}

internal sealed class MerchantService(
    IMerchantRepository repository, TimeProvider timeProvider, ILogger<MerchantService> logger) : IMerchantService
{
    public async Task<IReadOnlyList<MerchantDto>> ListActiveAsync(CancellationToken cancellationToken = default)
    {
        var dayStart = timeProvider.GetUtcNow().UtcDateTime.Date;
        var merchants = await repository.ListActiveWithVolumeAsync(
            DateTime.SpecifyKind(dayStart, DateTimeKind.Utc),
            DateTime.SpecifyKind(dayStart.AddDays(1), DateTimeKind.Utc),
            cancellationToken);
        logger.LogInformation("Comercios activos listados: {Count}", merchants.Count);
        return merchants;
    }
}

public interface ITransactionService
{
    Task<PagedResult<TransactionDto>> ListAsync(
        TransactionListQuery query, CancellationToken cancellationToken = default);

    Task<PagedResult<FailedTransactionDto>> ListFailedAsync(
        FailedListQuery query, CancellationToken cancellationToken = default);
}

internal sealed class TransactionService(
    ITransactionRepository transactions,
    IFailedTransactionRepository failedTransactions,
    ILogger<TransactionService> logger) : ITransactionService
{
    public async Task<PagedResult<TransactionDto>> ListAsync(
        TransactionListQuery query, CancellationToken cancellationToken = default)
    {
        var errors = new ValidationErrors();
        QueryValidation.ValidatePaging(query.Page, query.PageSize, errors);

        var panHash = string.IsNullOrWhiteSpace(query.PanHash) ? null : query.PanHash.Trim().ToLowerInvariant();
        if (panHash is not null && !QueryValidation.IsPanHash(panHash))
        {
            errors.Add("panHash", "Debe ser un HMAC-SHA256 en hexadecimal (64 caracteres).");
        }

        var maskedPan = string.IsNullOrWhiteSpace(query.MaskedPan) ? null : query.MaskedPan.Trim();
        if (maskedPan is not null && !QueryValidation.IsMaskedPan(maskedPan))
        {
            errors.Add("maskedPan", "Formato esperado: 6 dígitos, asteriscos y 4 dígitos (453201******8899).");
        }

        errors.ThrowIfAny();

        var filter = query with { PanHash = panHash, MaskedPan = maskedPan };
        var items = await transactions.ListAsync(
            filter, QueryValidation.Offset(query.Page, query.PageSize), query.PageSize, cancellationToken);
        var total = await transactions.CountAsync(filter, cancellationToken);

        // No se registran PanHash ni PAN: solo qué filtros se usaron.
        logger.LogInformation(
            "Transacciones consultadas: {Count} de {Total} (MerchantId={MerchantId}, BatchId={BatchId}, PorTarjeta={ByCard})",
            items.Count, total, query.MerchantId, query.BatchId, panHash is not null || maskedPan is not null);

        return new PagedResult<TransactionDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<PagedResult<FailedTransactionDto>> ListFailedAsync(
        FailedListQuery query, CancellationToken cancellationToken = default)
    {
        var errors = new ValidationErrors();
        QueryValidation.ValidatePaging(query.Page, query.PageSize, errors);
        errors.ThrowIfAny();

        var items = await failedTransactions.ListPendingAsync(
            query.BatchId, QueryValidation.Offset(query.Page, query.PageSize), query.PageSize, cancellationToken);
        var total = await failedTransactions.CountPendingAsync(query.BatchId, cancellationToken);

        logger.LogInformation(
            "DLQ consultada: {Count} de {Total} pendientes (BatchId={BatchId})", items.Count, total, query.BatchId);
        return new PagedResult<FailedTransactionDto>(items, query.Page, query.PageSize, total);
    }
}

public interface IBatchService
{
    Task<PagedResult<BatchDto>> ListAsync(BatchListQuery query, CancellationToken cancellationToken = default);

    Task<BatchDto> ApproveAsync(long batchId, CancellationToken cancellationToken = default);
}

internal sealed class BatchService(
    IBatchRepository batches,
    IAuditRepository audit,
    IDbSession session,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    ILogger<BatchService> logger) : IBatchService
{
    public async Task<PagedResult<BatchDto>> ListAsync(
        BatchListQuery query, CancellationToken cancellationToken = default)
    {
        var errors = new ValidationErrors();
        QueryValidation.ValidatePaging(query.Page, query.PageSize, errors);

        if (query.Status is not null && !QueryValidation.BatchStatuses.Contains(query.Status))
        {
            errors.Add("status", $"Valores permitidos: {string.Join(", ", QueryValidation.BatchStatuses)}.");
        }

        if (query.From is { } from && query.To is { } to && from > to)
        {
            errors.Add("from", "La fecha inicial no puede ser posterior a la final.");
        }

        errors.ThrowIfAny();

        var fromUtc = query.From?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var toExclusiveUtc = query.To?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var items = await batches.ListAsync(
            fromUtc, toExclusiveUtc, query.Status,
            QueryValidation.Offset(query.Page, query.PageSize), query.PageSize, cancellationToken);
        var total = await batches.CountAsync(fromUtc, toExclusiveUtc, query.Status, cancellationToken);

        logger.LogInformation("Lotes consultados: {Count} de {Total}", items.Count, total);
        return new PagedResult<BatchDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<BatchDto> ApproveAsync(long batchId, CancellationToken cancellationToken = default)
    {
        var user = currentUser.Name;

        // Transacción corta: bloqueo de fila, cambio de estado y auditoría. Sin llamadas externas.
        var approved = await session.InTransactionAsync(async ct =>
        {
            var batch = await batches.LockByIdAsync(batchId, ct)
                ?? throw new NotFoundException($"El lote {batchId} no existe.");

            if (batch.Status != "Pending")
            {
                throw new ConflictException(
                    $"Solo se pueden aprobar lotes en estado Pending. Estado actual: {batch.Status}.");
            }

            var updated = await batches.SetStatusAsync(batchId, "Approved", user, ct);
            await audit.AddAsync(
                new Models.AuditEntry("SettlementBatch", batchId.ToString(), "BatchApproved"),
                correlation.CorrelationId, user, ct);
            return updated;
        }, cancellationToken);

        logger.LogInformation("Lote {BatchId} aprobado por {User}", batchId, user);
        return approved;
    }
}
