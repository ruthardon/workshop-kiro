using System.Net.Http.Json;
using BatchPagos.Models;
using Microsoft.Extensions.Logging;

namespace BatchPagos.Notifications;

/// <summary>
/// Cliente tipado del webhook. URL base, API key en cabecera, timeout y política de
/// reintentos se configuran en el registro de DI (<see cref="WebhookServiceCollectionExtensions"/>).
/// </summary>
public sealed class WebhookNotifier : IWebhookNotifier
{
    public const string CorrelationHeaderName = "X-Correlation-Id";
    public const int MinGroupSize = 25;
    public const int MaxGroupSize = 500;

    private readonly HttpClient _httpClient;
    private readonly ILogger<WebhookNotifier> _logger;

    public WebhookNotifier(HttpClient httpClient, ILogger<WebhookNotifier> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task NotifyBatchAsync(
        IReadOnlyCollection<ProcessedTransaction> batch,
        Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
            return;

        var items = batch as IReadOnlyList<ProcessedTransaction> ?? batch.ToList();
        var failedIds = new List<string>();
        Exception? lastError = null;

        foreach (var group in SplitIntoGroups(items))
        {
            try
            {
                await SendGroupAsync(group, correlationId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or WebhookNotificationException
                                           or TimeoutException or Polly.Timeout.TimeoutRejectedException)
            {
                _logger.LogError(ex,
                    "Fallo de notificación webhook tras reintentos. CorrelationId={CorrelationId} Registros={Count}",
                    correlationId, group.Count);
                failedIds.AddRange(group.Select(t => t.TransactionId));
                lastError = ex;
            }
        }

        if (failedIds.Count > 0)
        {
            throw new WebhookNotificationException(
                $"La notificación falló para {failedIds.Count} transacciones del lote.",
                failedIds,
                lastError);
        }
    }

    private async Task SendGroupAsync(
        IReadOnlyList<ProcessedTransaction> group,
        Guid correlationId,
        CancellationToken cancellationToken)
    {
        var payload = new WebhookPayload(
            correlationId,
            group.Select(t => new WebhookItem(
                t.TransactionId, t.CustomerId, t.Amount, t.Currency, t.Commission, t.Timestamp)).ToList());

        using var request = new HttpRequestMessage(HttpMethod.Post, (Uri?)null)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add(CorrelationHeaderName, correlationId.ToString());

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new WebhookNotificationException(
                $"El webhook respondió HTTP {(int)response.StatusCode}.",
                group.Select(t => t.TransactionId).ToList());
        }
    }

    /// <summary>
    /// Divide en grupos de máximo 500, repartidos de forma equilibrada para que ningún grupo
    /// quede por debajo de 25 salvo que el lote completo tenga menos de 25 registros.
    /// </summary>
    internal static IEnumerable<IReadOnlyList<ProcessedTransaction>> SplitIntoGroups(
        IReadOnlyList<ProcessedTransaction> items)
    {
        var groupCount = (items.Count + MaxGroupSize - 1) / MaxGroupSize;
        var baseSize = items.Count / groupCount;
        var remainder = items.Count % groupCount;

        var offset = 0;
        for (var i = 0; i < groupCount; i++)
        {
            var size = baseSize + (i < remainder ? 1 : 0);
            yield return items.Skip(offset).Take(size).ToList();
            offset += size;
        }
    }

    private sealed record WebhookItem(
        string TransactionId,
        string CustomerId,
        decimal Amount,
        string Currency,
        decimal Commission,
        DateTime Timestamp);

    private sealed record WebhookPayload(Guid CorrelationId, IReadOnlyList<WebhookItem> Transactions);
}
