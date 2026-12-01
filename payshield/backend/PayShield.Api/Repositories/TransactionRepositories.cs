using Dapper;
using PayShield.Api.Contracts;
using PayShield.Api.Data;
using PayShield.Api.Models;

namespace PayShield.Api.Repositories;

internal interface ITransactionRepository
{
    Task<IReadOnlyList<TransactionDto>> ListAsync(
        TransactionListQuery filter, int offset, int limit, CancellationToken cancellationToken = default);

    Task<long> CountAsync(TransactionListQuery filter, CancellationToken cancellationToken = default);

    /// <summary>Inserta la transacción. Devuelve null si la llave de idempotencia ya existe.</summary>
    Task<long?> InsertAsync(NewTransaction transaction, string user, CancellationToken cancellationToken = default);
}

internal sealed class TransactionRepository(IDbSession session) : ITransactionRepository
{
    private const string ListSql = """
        SELECT t.TransactionId, t.BatchId, t.MerchantId, m.BusinessName AS MerchantName, t.MaskedPan,
               t.GrossAmount, t.CommissionAmount, t.NetAmount, t.Currency, t.ProcessedAt
        FROM transactions t
        JOIN merchants m ON m.MerchantId = t.MerchantId
        WHERE t.IsDeleted = FALSE
          AND (@MerchantId IS NULL OR t.MerchantId = @MerchantId)
          AND (@BatchId IS NULL OR t.BatchId = @BatchId)
          AND (@PanHash IS NULL OR t.PanHash = @PanHash)
          AND (@MaskedPan IS NULL OR t.MaskedPan = @MaskedPan)
        ORDER BY t.ProcessedAt DESC, t.TransactionId DESC
        OFFSET @Offset LIMIT @Limit
        """;

    private const string CountSql = """
        SELECT COUNT(*)
        FROM transactions t
        WHERE t.IsDeleted = FALSE
          AND (@MerchantId IS NULL OR t.MerchantId = @MerchantId)
          AND (@BatchId IS NULL OR t.BatchId = @BatchId)
          AND (@PanHash IS NULL OR t.PanHash = @PanHash)
          AND (@MaskedPan IS NULL OR t.MaskedPan = @MaskedPan)
        """;

    private const string InsertSql = """
        INSERT INTO transactions (BatchId, MerchantId, MaskedPan, PanHash, GrossAmount, CommissionAmount,
                                  NetAmount, Currency, ProcessedAt, IdempotencyKey, CreatedBy)
        VALUES (@BatchId, @MerchantId, @MaskedPan, @PanHash, @GrossAmount, @CommissionAmount,
                @NetAmount, @Currency, @ProcessedAt, @IdempotencyKey, @User)
        ON CONFLICT (IdempotencyKey) DO NOTHING
        RETURNING TransactionId
        """;

    public async Task<IReadOnlyList<TransactionDto>> ListAsync(
        TransactionListQuery filter, int offset, int limit, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<TransactionDto>(new CommandDefinition(
            ListSql,
            new
            {
                filter.MerchantId, filter.BatchId, filter.PanHash, filter.MaskedPan, Offset = offset, Limit = limit,
            },
            session.Transaction,
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task<long> CountAsync(TransactionListQuery filter, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            CountSql,
            new { filter.MerchantId, filter.BatchId, filter.PanHash, filter.MaskedPan },
            session.Transaction,
            cancellationToken: cancellationToken));
    }

    public async Task<long?> InsertAsync(
        NewTransaction transaction, string user, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            InsertSql,
            new
            {
                transaction.BatchId,
                transaction.MerchantId,
                transaction.MaskedPan,
                transaction.PanHash,
                transaction.GrossAmount,
                transaction.CommissionAmount,
                transaction.NetAmount,
                transaction.Currency,
                transaction.ProcessedAt,
                transaction.IdempotencyKey,
                User = user,
            },
            session.Transaction,
            cancellationToken: cancellationToken));
    }
}

internal interface IFailedTransactionRepository
{
    Task<IReadOnlyList<FailedTransactionDto>> ListPendingAsync(
        long? batchId, int offset, int limit, CancellationToken cancellationToken = default);

    Task<long> CountPendingAsync(long? batchId, CancellationToken cancellationToken = default);

    Task<FailedRow?> LockByIdAsync(long failedId, CancellationToken cancellationToken = default);

    Task MarkResolvedAsync(long failedId, string user, CancellationToken cancellationToken = default);

    /// <summary>Incrementa RetryCount y registra el motivo del rechazo. Devuelve el nuevo RetryCount.</summary>
    Task<int> RegisterRejectedRetryAsync(
        long failedId, string errorDetail, string user, CancellationToken cancellationToken = default);
}

internal sealed class FailedTransactionRepository(IDbSession session) : IFailedTransactionRepository
{
    private const string ListSql = """
        SELECT f.FailedId, f.BatchId, b.Status AS BatchStatus, f.MerchantId, m.BusinessName AS MerchantName,
               f.MaskedPan, f.AttemptedAmount, f.Currency, f.ErrorCode, f.ErrorDetail, f.RetryCount, f.CreatedAt
        FROM failed_transactions f
        JOIN merchants m ON m.MerchantId = f.MerchantId
        JOIN settlement_batches b ON b.BatchId = f.BatchId
        WHERE f.IsDeleted = FALSE AND f.IsResolved = FALSE
          AND (@BatchId IS NULL OR f.BatchId = @BatchId)
        ORDER BY f.CreatedAt DESC, f.FailedId DESC
        OFFSET @Offset LIMIT @Limit
        """;

    private const string CountSql = """
        SELECT COUNT(*)
        FROM failed_transactions
        WHERE IsDeleted = FALSE AND IsResolved = FALSE
          AND (@BatchId IS NULL OR BatchId = @BatchId)
        """;

    private const string LockSql = """
        SELECT FailedId, BatchId, MerchantId, PanHash, MaskedPan, AttemptedAmount, Currency, ErrorCode,
               RetryCount, IsResolved
        FROM failed_transactions
        WHERE FailedId = @FailedId AND IsDeleted = FALSE
        FOR UPDATE
        """;

    private const string ResolveSql = """
        UPDATE failed_transactions
        SET IsResolved = TRUE, UpdatedAt = now(), UpdatedBy = @User
        WHERE FailedId = @FailedId
        """;

    private const string RejectSql = """
        UPDATE failed_transactions
        SET RetryCount = RetryCount + 1, ErrorDetail = @ErrorDetail, UpdatedAt = now(), UpdatedBy = @User
        WHERE FailedId = @FailedId
        RETURNING RetryCount
        """;

    public async Task<IReadOnlyList<FailedTransactionDto>> ListPendingAsync(
        long? batchId, int offset, int limit, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<FailedTransactionDto>(new CommandDefinition(
            ListSql, new { BatchId = batchId, Offset = offset, Limit = limit }, session.Transaction, cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task<long> CountPendingAsync(long? batchId, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            CountSql, new { BatchId = batchId }, session.Transaction, cancellationToken: cancellationToken));
    }

    public async Task<FailedRow?> LockByIdAsync(long failedId, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<FailedRow>(new CommandDefinition(
            LockSql, new { FailedId = failedId }, session.Transaction, cancellationToken: cancellationToken));
    }

    public async Task MarkResolvedAsync(long failedId, string user, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            ResolveSql, new { FailedId = failedId, User = user }, session.Transaction,
            cancellationToken: cancellationToken));
    }

    public async Task<int> RegisterRejectedRetryAsync(
        long failedId, string errorDetail, string user, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            RejectSql,
            new { FailedId = failedId, ErrorDetail = errorDetail, User = user },
            session.Transaction,
            cancellationToken: cancellationToken));
    }
}

internal interface IAuditRepository
{
    Task AddAsync(AuditEntry entry, Guid correlationId, string performedBy, CancellationToken cancellationToken = default);
}

internal sealed class AuditRepository(IDbSession session) : IAuditRepository
{
    private const string InsertSql = """
        INSERT INTO audit_logs (CorrelationId, EntityName, EntityId, Action, PerformedBy, TimestampUtc, CreatedBy)
        VALUES (@CorrelationId, @EntityName, @EntityId, @Action, @PerformedBy, now(), @PerformedBy)
        """;

    public async Task AddAsync(
        AuditEntry entry, Guid correlationId, string performedBy, CancellationToken cancellationToken = default)
    {
        var connection = await session.GetConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            InsertSql,
            new
            {
                CorrelationId = correlationId,
                entry.EntityName,
                entry.EntityId,
                entry.Action,
                PerformedBy = performedBy,
            },
            session.Transaction,
            cancellationToken: cancellationToken));
    }
}
