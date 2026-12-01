using Microsoft.Extensions.Options;
using PayShield.Api.Contracts;
using PayShield.Api.Data;
using PayShield.Api.Infrastructure;
using PayShield.Api.Models;
using PayShield.Api.Options;
using PayShield.Api.Repositories;

namespace PayShield.Api.Services;

public interface IDlqService
{
    /// <summary>
    /// Reprocesa una transacción de la DLQ. Si pasa las validaciones, la mueve a transactions,
    /// la marca resuelta, actualiza los totales del lote y audita. Si no, incrementa RetryCount y audita.
    /// </summary>
    Task<RetryResultDto> RetryAsync(long failedId, CancellationToken cancellationToken = default);
}

internal sealed class DlqService(
    IFailedTransactionRepository failedTransactions,
    ITransactionRepository transactions,
    IBatchRepository batches,
    IMerchantRulesRepository merchants,
    IAuditRepository audit,
    IDbSession session,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    TimeProvider timeProvider,
    IOptions<DlqOptions> options,
    ILogger<DlqService> logger) : IDlqService
{
    private static readonly string[] OpenBatchStatuses = ["Pending", "Completed"];

    public async Task<RetryResultDto> RetryAsync(long failedId, CancellationToken cancellationToken = default)
    {
        var user = currentUser.Name;
        var result = await session.InTransactionAsync(ct => RetryInTransactionAsync(failedId, user, ct), cancellationToken);

        if (result.Succeeded)
        {
            logger.LogInformation(
                "Rechazo {FailedId} reprocesado como transacción {TransactionId} por {User}",
                failedId, result.TransactionId, user);
        }
        else
        {
            logger.LogWarning(
                "Reproceso de {FailedId} rechazado: {Reason} (intento {RetryCount})",
                failedId, result.Message, result.RetryCount);
        }

        return result;
    }

    private async Task<RetryResultDto> RetryInTransactionAsync(
        long failedId, string user, CancellationToken cancellationToken)
    {
        // Orden de bloqueo fijo (rechazo, lote, comercio) para evitar deadlocks entre reprocesos.
        var failed = await failedTransactions.LockByIdAsync(failedId, cancellationToken)
            ?? throw new NotFoundException($"El rechazo {failedId} no existe.");

        if (failed.IsResolved)
        {
            throw new ConflictException($"El rechazo {failedId} ya fue resuelto.");
        }

        var batch = await batches.LockByIdAsync(failed.BatchId, cancellationToken)
            ?? throw new NotFoundException($"El lote {failed.BatchId} del rechazo no existe.");
        var merchant = await merchants.LockByIdAsync(failed.MerchantId, cancellationToken);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var rejection = await ValidateAsync(failed, batch, merchant, now, cancellationToken);

        if (rejection is not null || merchant is null)
        {
            return await RejectAsync(failed, rejection ?? "El comercio no existe.", user, cancellationToken);
        }

        var commission = Math.Round(failed.AttemptedAmount * merchant.CommissionRate, 4, MidpointRounding.AwayFromZero);
        var transactionId = await transactions.InsertAsync(
            new NewTransaction(
                failed.BatchId,
                failed.MerchantId,
                failed.MaskedPan,
                failed.PanHash,
                failed.AttemptedAmount,
                commission,
                failed.AttemptedAmount - commission,
                failed.Currency,
                now,
                $"DLQ-{failed.FailedId}"),
            user,
            cancellationToken) ?? throw new ConflictException($"El rechazo {failedId} ya fue reprocesado.");

        await failedTransactions.MarkResolvedAsync(failedId, user, cancellationToken);
        await batches.AddToTotalsAsync(failed.BatchId, failed.AttemptedAmount, commission, user, cancellationToken);
        await audit.AddAsync(
            new AuditEntry("FailedTransaction", failedId.ToString(), "FailedTransactionRetried"),
            correlation.CorrelationId, user, cancellationToken);

        return new RetryResultDto(
            failedId, true, "Transacción reprocesada correctamente.", transactionId,
            failed.RetryCount + 1, failed.ErrorCode, string.Empty);
    }

    /// <summary>Devuelve el motivo del rechazo, o null si la transacción puede reprocesarse.</summary>
    private async Task<string?> ValidateAsync(
        FailedRow failed, BatchLockRow batch, MerchantRow? merchant, DateTime now, CancellationToken cancellationToken)
    {
        var settings = options.Value;

        if (settings.NonRetryableErrorCodes.Contains(failed.ErrorCode, StringComparer.Ordinal))
        {
            return $"El error {failed.ErrorCode} es permanente y no admite reproceso.";
        }

        if (failed.RetryCount >= settings.MaxRetries)
        {
            return $"Se alcanzó el máximo de {settings.MaxRetries} reintentos.";
        }

        if (!OpenBatchStatuses.Contains(batch.Status))
        {
            return $"El lote {batch.BatchId} está en estado {batch.Status} y no admite cambios.";
        }

        if (merchant is null)
        {
            return "El comercio no existe.";
        }

        if (merchant.Status != "Active")
        {
            return $"El comercio está en estado {merchant.Status}.";
        }

        var dayStart = DateTime.SpecifyKind(now.Date, DateTimeKind.Utc);
        var todayVolume = await merchants.GetVolumeAsync(
            merchant.MerchantId, dayStart, dayStart.AddDays(1), cancellationToken);

        return todayVolume + failed.AttemptedAmount > merchant.MaxDailyLimit
            ? "El monto excede el límite diario del comercio."
            : null;
    }

    private async Task<RetryResultDto> RejectAsync(
        FailedRow failed, string reason, string user, CancellationToken cancellationToken)
    {
        var detail = $"Reintento rechazado: {reason}";
        var retryCount = await failedTransactions.RegisterRejectedRetryAsync(
            failed.FailedId, detail[..Math.Min(detail.Length, 500)], user, cancellationToken);

        await audit.AddAsync(
            new AuditEntry("FailedTransaction", failed.FailedId.ToString(), "FailedTransactionRetryRejected"),
            correlation.CorrelationId, user, cancellationToken);

        return new RetryResultDto(failed.FailedId, false, reason, null, retryCount, failed.ErrorCode, detail);
    }
}
