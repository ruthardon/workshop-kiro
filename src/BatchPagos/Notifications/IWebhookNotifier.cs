using BatchPagos.Models;

namespace BatchPagos.Notifications;

public interface IWebhookNotifier
{
    /// <summary>
    /// Notifica el lote ya confirmado en BD. Lanza <see cref="WebhookNotificationException"/>
    /// si, tras agotar los reintentos, algún grupo no pudo entregarse.
    /// </summary>
    Task NotifyBatchAsync(
        IReadOnlyCollection<ProcessedTransaction> batch,
        Guid correlationId,
        CancellationToken cancellationToken = default);
}
