namespace BatchPagos.Notifications;

/// <summary>
/// Fallo de notificación tras agotar reintentos. El llamador debe registrar
/// <see cref="FailedTransactionIds"/> en failed_transactions con motivo <see cref="Reason"/>.
/// </summary>
public sealed class WebhookNotificationException : Exception
{
    public const string Reason = "ERROR_NOTIFICACION";

    public IReadOnlyList<string> FailedTransactionIds { get; }

    public WebhookNotificationException(
        string message,
        IReadOnlyList<string> failedTransactionIds,
        Exception? innerException = null)
        : base(message, innerException)
    {
        FailedTransactionIds = failedTransactionIds;
    }
}
