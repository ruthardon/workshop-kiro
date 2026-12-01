using System.Collections.Frozen;

namespace BatchPagos.Services;

/// <summary>
/// Resuelve el estado de un cliente contra el Catalogo_Clientes precargado (O(1), sin consultas a BD).
/// </summary>
public static class CustomerStatusResolver
{
    public const string Unknown = "UNKNOWN";
    public const string Blocked = "BLOCKED";
    public const string ClienteNoHabilitado = "CLIENTE_NO_HABILITADO";

    /// <summary>
    /// Devuelve el estado del cliente (<see cref="Unknown"/> si no existe en el catálogo) y,
    /// si el estado es UNKNOWN o BLOCKED, el motivo de rechazo CLIENTE_NO_HABILITADO.
    /// </summary>
    public static CustomerResolution Resolve(FrozenDictionary<string, string> catalog, string customerId)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var status = customerId is not null && catalog.TryGetValue(customerId, out var found) && !string.IsNullOrWhiteSpace(found)
            ? found
            : Unknown;

        var habilitado = status is not (Unknown or Blocked);
        return new CustomerResolution(status, habilitado ? null : ClienteNoHabilitado);
    }
}

/// <param name="Status">Estado resuelto (ACTIVE, VIP, BLOCKED, UNKNOWN, ...).</param>
/// <param name="RejectionReason">null si el cliente está habilitado; CLIENTE_NO_HABILITADO en caso contrario.</param>
public readonly record struct CustomerResolution(string Status, string? RejectionReason)
{
    public bool IsRejected => RejectionReason is not null;
}
