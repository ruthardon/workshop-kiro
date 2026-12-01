using System.ComponentModel.DataAnnotations;

namespace PayShield.Api.Options;

/// <summary>Reglas de reproceso de la DLQ. Se enlaza desde la sección "Dlq".</summary>
public sealed class DlqOptions
{
    public const string SectionName = "Dlq";

    [Range(1, 100)]
    public int MaxRetries { get; init; } = 5;

    /// <summary>Códigos de error permanentes: reintentar no cambia el resultado.</summary>
    public string[] NonRetryableErrorCodes { get; init; } = [];
}
