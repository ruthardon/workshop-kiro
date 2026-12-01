using System.Collections.Frozen;
using BatchPagos.Models;

namespace BatchPagos.Data;

public interface ITransactionRepository
{
    Task<FrozenDictionary<string, string>> LoadCustomerCatalogAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Persiste el lote en una transacción. Devuelve <c>true</c> si el lote se confirmó; <c>false</c> si falló
    /// por un error no transitorio (la transacción se revierte y las filas se registran como ERROR_PERSISTENCIA).
    /// </summary>
    Task<bool> PersistBatchAsync(
        IReadOnlyCollection<ProcessedTransaction> batch,
        string batchDate,
        CancellationToken cancellationToken = default);

    Task RecordFailuresAsync(
        IReadOnlyCollection<FailedTransaction> failures,
        CancellationToken cancellationToken = default);
}
