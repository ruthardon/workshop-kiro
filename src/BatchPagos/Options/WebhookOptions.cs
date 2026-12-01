using Microsoft.Extensions.Options;

namespace BatchPagos.Options;

/// <summary>Configuración del webhook. La URL y la API key llegan por IConfiguration (user-secrets / variables de entorno).</summary>
public sealed class WebhookOptions
{
    public const string SectionName = "Webhook";
    public const string ApiKeyHeaderName = "X-Api-Key";

    public string? Url { get; init; }
    public string? ApiKey { get; init; }
}

public sealed class WebhookOptionsValidator : IValidateOptions<WebhookOptions>
{
    public ValidateOptionsResult Validate(string? name, WebhookOptions options)
    {
        var errors = new List<string>();

        // Solo se reporta el nombre de la clave faltante, nunca su valor (Requirement 12.6).
        if (string.IsNullOrWhiteSpace(options.Url))
            errors.Add($"Falta la clave de configuración obligatoria '{WebhookOptions.SectionName}:Url'.");
        else if (!Uri.TryCreate(options.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            errors.Add($"'{WebhookOptions.SectionName}:Url' debe ser una URL https absoluta.");

        if (string.IsNullOrWhiteSpace(options.ApiKey))
            errors.Add($"Falta la clave de configuración obligatoria '{WebhookOptions.SectionName}:ApiKey'.");

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}
