using Microsoft.Extensions.Logging.Abstractions;
using PayShield.Api.Data;
using PayShield.Api.Infrastructure;

namespace PayShield.Api.Tests;

/// <summary>Sesión falsa: ejecuta el trabajo directamente y cuenta las transacciones abiertas.</summary>
internal sealed class FakeDbSession : IDbSession
{
    public int TransactionsStarted { get; private set; }
    public System.Data.IDbTransaction? Transaction => null;

    public Task<System.Data.IDbConnection> GetConnectionAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public async Task<T> InTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        TransactionsStarted++;
        return await work(cancellationToken);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeUser(string name = "tester") : ICurrentUser
{
    public string Name { get; } = name;
}

internal sealed class FakeCorrelation(Guid id) : ICorrelationContext
{
    public Guid CorrelationId { get; } = id;
}

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal static class Log
{
    public static NullLogger<T> For<T>() => NullLogger<T>.Instance;
}
