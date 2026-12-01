using Dapper;
using PayShield.Api.Contracts;
using PayShield.Api.Data;
using PayShield.Api.Models;

namespace PayShield.Api.Repositories;

internal interface IBatchRepository
{
    Task<IReadOnlyList<BatchDto>> ListAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc, string? status, int offset, int limit,
        CancellationToken cancellationToken = default);

    Task<long> CountAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc, string? status, CancellationToken cancellationToken = default);

    /// <summary>Bloquea la fila del lote (FOR UPDATE) hasta el fin de la transacción.</summary>
    Task<BatchLockRow?> LockByIdAsync(long batchId, CancellationToken cancellationToken = default);

    Task<BatchDto> SetStatusAsync(
        long batchId, string status, string user, CancellationToken cancellationToken = default);

    Task AddToTotalsAsync(
        long batchId, decimal grossAmount, decimal commissionAmount, string user,
        CancellationToken cancellationToken = default);
}

internal sealed class BatchRepository(IDbSession session) : IBatchRepository
{
    private const string ListSql = """
        SELECT BatchId, BatchDate, TotalTransactions, TotalGrossAmount, TotalCommissionAmount, Status
        FROM settlement_batches
        WHERE IsDeleted = FALSE
          AND (CAST(@FromUtc AS timestamptz) IS NULL OR BatchDate >= CAST(@FromUtc AS timestamptz))
          AND (CAST(@ToExclusiveUtc AS timestamptz) IS NULL OR BatchDate < CAST(@ToExclusiveUtc AS timestamptz))
          AND (@Status IS NULL OR Status = @Status)
        ORDER BY BatchDate DESC, BatchId DESC
        OFFSET @Offset LIMIT @Limit
        """;

    private const string CountSql = """
        SELECT COUNT(*)
        FROM settlement_batches
        WHERE IsDeleted = FALSE
          AND (CAST(@FromUtc AS timestamptz) IS NULL OR BatchDate >= CAST(@FromUtc AS timestamptz))
          AND (CAST(@ToExclusiveUtc AS timestamptz) IS NULL OR BatchDate < CAST(@ToExclusiveUtc AS timestamptz))
          AND (@Status IS NULL OR Status = @Status)
        """;

    private const string LockSql = """
        SELECT BatchId, Status
        FROM settlement_batches
        WHERE BatchId = @BatchId AND IsDeleted = FALSE
        FOR UPDATE
        """;

    private const string SetStatusSql = """
        UPDATE settlement_batches
        SET Status = @Status, UpdatedAt = now(), UpdatedBy = @User
        WHERE BatchId = @BatchId AND IsDeleted = FALSE
        RETURNING BatchId, BatchDate, TotalTransactions, TotalGrossAmount, TotalCommissionAmount, Status
        """;

    private const string AddTotalsSql = """
        UPDATE settlement_batches
        SET TotalTransactions     = TotalTransactions + 1,
            TotalGrossAmount      = TotalGrossAmount + @Gross,
            TotalCommissionAmount = TotalCommissionAmount + @Commission,
            UpdatedAt             = now(),
            UpdatedBy             = @User
        WHERE BatchId = @BatchId AND IsDeleted = FALSE
        """;

    public async Task<IReadOnlyList<BatchDto>> ListAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc, string? status, int offset, int limit,
        CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<BatchDto>(new CommandDefinition(
            ListSql,
            new { FromUtc = fromUtc, ToExclusiveUtc = toExclusiveUtc, Status = status, Offset = offset, Limit = limit },
            session.Transaction,
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task<long> CountAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc, string? status, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            CountSql,
            new { FromUtc = fromUtc, ToExclusiveUtc = toExclusiveUtc, Status = status },
            session.Transaction,
            cancellationToken: cancellationToken));
    }

    public async Task<BatchLockRow?> LockByIdAsync(long batchId, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<BatchLockRow>(new CommandDefinition(
            LockSql, new { BatchId = batchId }, session.Transaction, cancellationToken: cancellationToken));
    }

    public async Task<BatchDto> SetStatusAsync(
        long batchId, string status, string user, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.QuerySingleAsync<BatchDto>(new CommandDefinition(
            SetStatusSql,
            new { BatchId = batchId, Status = status, User = user },
            session.Transaction,
            cancellationToken: cancellationToken));
    }

    public async Task AddToTotalsAsync(
        long batchId, decimal grossAmount, decimal commissionAmount, string user,
        CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            AddTotalsSql,
            new { BatchId = batchId, Gross = grossAmount, Commission = commissionAmount, User = user },
            session.Transaction,
            cancellationToken: cancellationToken));
    }
}
