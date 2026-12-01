namespace BatchPagos.Models;

public readonly record struct ValidationResult(bool EsValida, string? Motivo)
{
    public static ValidationResult Valida => new(true, null);

    public static ValidationResult Rechazada(string motivo) => new(false, motivo);
}
