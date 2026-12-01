using System.Data;
using Npgsql;

namespace PayShield.Api.Data;

/// <summary>
/// Conexión por request (Scoped) compartida por los repositorios. Abre la conexión al primer uso
/// y permite ejecutar un bloque dentro de una transacción corta.
/// </summary>
public interface IDbSession : IAsyncDisposable
{
    IDbTransaction? Transaction { get; }

    Task<IDbConnection> GetConnectionAsync(CancellationToken cancellationToken = default);

    Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default);
}

public sealed class DbSession(NpgsqlDataSource dataSource) : IDbSession
{
    private NpgsqlConnection? _connection;
    private NpgsqlTransaction? _transaction;

    public IDbTransaction? Transaction => _transaction;

    public async Task<IDbConnection> GetConnectionAsync(CancellationToken cancellationToken = default)
    {
        _connection ??= await dataSource.OpenConnectionAsync(cancellationToken);
        return _connection;
    }

    public async Task<T> InTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        if (_transaction is not null)
        {
            throw new InvalidOperationException("Ya existe una transacción activa en esta sesión.");
        }

        await GetConnectionAsync(cancellationToken);
        _transaction = await _connection!.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await work(cancellationToken);
            await _transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            // Rollback sin token: debe completarse aunque la solicitud se haya cancelado. Se relanza.
            await _transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }
}
