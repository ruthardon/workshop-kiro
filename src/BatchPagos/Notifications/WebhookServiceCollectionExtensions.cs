using System.Net;
using System.Security.Authentication;
using BatchPagos.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;
using Polly.Timeout;

namespace BatchPagos.Notifications;

public static class WebhookServiceCollectionExtensions
{
    /// <summary>
    /// Registra <see cref="IWebhookNotifier"/> como cliente tipado con API key en cabecera,
    /// TLS 1.2+ con validación de certificados, timeout por intento y reintentos con backoff exponencial y jitter.
    /// Requiere que <see cref="BatchOptions"/> esté registrado (Options pattern).
    /// </summary>
    public static IServiceCollection AddWebhookNotifier(this IServiceCollection services)
    {
        services.AddSingleton<IValidateOptions<WebhookOptions>, WebhookOptionsValidator>();
        services.AddOptions<WebhookOptions>()
            .BindConfiguration(WebhookOptions.SectionName)
            .ValidateOnStart();

        services.AddHttpClient<IWebhookNotifier, WebhookNotifier>((sp, client) =>
            {
                var webhook = sp.GetRequiredService<IOptions<WebhookOptions>>().Value;
                client.BaseAddress = new Uri(webhook.Url!, UriKind.Absolute);
                // La API key viaja en cabecera, nunca en la URL (Requirement 12.5).
                client.DefaultRequestHeaders.Add(WebhookOptions.ApiKeyHeaderName, webhook.ApiKey);
                // El timeout se aplica por intento mediante la estrategia de resiliencia.
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                // Validación de certificados por defecto (sin callback permisivo) y TLS 1.2+.
                SslOptions = { EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 },
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            })
            .AddResilienceHandler("webhook", (builder, context) =>
            {
                var batch = context.ServiceProvider.GetRequiredService<IOptions<BatchOptions>>().Value;

                builder.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = batch.MaxRetryAttempts,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    Delay = TimeSpan.FromSeconds(1),
                    ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome))
                });

                builder.AddTimeout(TimeSpan.FromSeconds(batch.HttpTimeoutSeconds));
            });

        return services;
    }

    private static bool IsTransient(Outcome<HttpResponseMessage> outcome)
    {
        if (outcome.Exception is HttpRequestException or TimeoutRejectedException)
            return true;

        return outcome.Result?.StatusCode is
            HttpStatusCode.TooManyRequests
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
    }
}
