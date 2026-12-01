using Dapper;
using PayShield.Api.Contracts;
using PayShield.Api.Data;
using PayShield.Api.Models;

namespace PayShield.Api.Repositories;

public interface IDashboardRepository
{
    Task<DashboardKpisDto> GetKpisAsync(CancellationToken cancellationToken = default);
}

internal sealed class DashboardRepository(IDbSession session) : IDashboardRepository
{
    // "Liquidado" = transacciones de lotes Completed o Approved. Rechazos = pendientes de la DLQ.
    private const string KpiSql = """
        SELECT
            COALESCE((SELECT SUM(t.GrossAmount)
                      FROM transactions t
                      JOIN settlement_batches b ON b.BatchId = t.BatchId
                      WHERE t.IsDeleted = FALSE AND b.IsDeleted = FALSE
                        AND b.Status IN ('Completed', 'Approved')), 0)              AS SettledVolume,
            COALESCE((SELECT SUM(t.CommissionAmount)
                      FROM transactions t
                      JOIN settlement_batches b ON b.BatchId = t.BatchId
                      WHERE t.IsDeleted = FALSE AND b.IsDeleted = FALSE
                        AND b.Status IN ('Completed', 'Approved')), 0)              AS Commissions,
            (SELECT COUNT(*) FROM transactions WHERE IsDeleted = FALSE)             AS ApprovedCount,
            (SELECT COUNT(*) FROM failed_transactions
              WHERE IsDeleted = FALSE AND IsResolved = FALSE)                       AS PendingRejections,
            (SELECT COUNT(*)::int FROM merchants
              WHERE IsDeleted = FALSE AND Status = 'Active')                        AS ActiveMerchants
        """;

    public async Task<DashboardKpisDto> GetKpisAsync(CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleAsync<KpiRow>(
            new CommandDefinition(KpiSql, transaction: session.Transaction, cancellationToken: cancellationToken));

        var total = row.ApprovedCount + row.PendingRejections;
        var rate = total == 0 ? 0m : Math.Round((decimal)row.PendingRejections / total, 4);
        return new DashboardKpisDto(row.SettledVolume, row.Commissions, rate, row.ActiveMerchants);
    }
}

public interface IMerchantRepository
{
    Task<IReadOnlyList<MerchantDto>> ListActiveWithVolumeAsync(
        DateTime dayStartUtc, DateTime dayEndUtc, CancellationToken cancellationToken = default);
}

internal interface IMerchantRulesRepository
{
    /// <summary>Bloquea la fila del comercio (FOR UPDATE) para serializar la validación del límite diario.</summary>
    Task<MerchantRow?> LockByIdAsync(long merchantId, CancellationToken cancellationToken = default);

    Task<decimal> GetVolumeAsync(
        long merchantId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}

internal sealed class MerchantRepository(IDbSession session) : IMerchantRepository, IMerchantRulesRepository
{
    private const string ListSql = """
        SELECT m.MerchantId, m.BusinessName, m.TaxId, m.CommissionRate, m.Status, m.MaxDailyLimit,
               COALESCE(SUM(t.GrossAmount), 0) AS TodayVolume
        FROM merchants m
        LEFT JOIN transactions t
               ON t.MerchantId = m.MerchantId
              AND t.IsDeleted = FALSE
              AND t.ProcessedAt >= @DayStart AND t.ProcessedAt < @DayEnd
        WHERE m.IsDeleted = FALSE AND m.Status = 'Active'
        GROUP BY m.MerchantId, m.BusinessName, m.TaxId, m.CommissionRate, m.Status, m.MaxDailyLimit
        ORDER BY TodayVolume DESC, m.BusinessName
        """;

    private const string LockSql = """
        SELECT MerchantId, Status, CommissionRate, MaxDailyLimit
        FROM merchants
        WHERE MerchantId = @MerchantId AND IsDeleted = FALSE
        FOR UPDATE
        """;

    private const string VolumeSql = """
        SELECT COALESCE(SUM(GrossAmount), 0)
        FROM transactions
        WHERE MerchantId = @MerchantId AND IsDeleted = FALSE
          AND ProcessedAt >= @FromUtc AND ProcessedAt < @ToUtc
        """;

    public async Task<IReadOnlyList<MerchantDto>> ListActiveWithVolumeAsync(
        DateTime dayStartUtc, DateTime dayEndUtc, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<MerchantDto>(new CommandDefinition(
            ListSql,
            new { DayStart = dayStartUtc, DayEnd = dayEndUtc },
            session.Transaction,
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task<MerchantRow?> LockByIdAsync(long merchantId, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<MerchantRow>(new CommandDefinition(
            LockSql, new { MerchantId = merchantId }, session.Transaction, cancellationToken: cancellationToken));
    }

    public async Task<decimal> GetVolumeAsync(
        long merchantId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<decimal>(new CommandDefinition(
            VolumeSql,
            new { MerchantId = merchantId, FromUtc = fromUtc, ToUtc = toUtc },
            session.Transaction,
            cancellationToken: cancellationToken));
    }
}
