using BatchPagos.Models;

namespace BatchPagos.Validation;

public sealed class TransactionValidator : ITransactionValidator
{
    public const string CamposObligatorios = "CAMPOS_OBLIGATORIOS";
    public const string MontoInvalido = "MONTO_INVALIDO";
    public const string MonedaInvalida = "MONEDA_INVALIDA";

    public ValidationResult Validate(Transaccion transaccion)
    {
        ArgumentNullException.ThrowIfNull(transaccion);

        if (string.IsNullOrWhiteSpace(transaccion.TransactionId)
            || string.IsNullOrWhiteSpace(transaccion.CustomerId))
        {
            return ValidationResult.Rechazada(CamposObligatorios);
        }

        if (transaccion.Amount <= 0)
        {
            return ValidationResult.Rechazada(MontoInvalido);
        }

        if (transaccion.Currency is not ("USD" or "DOP" or "EUR"))
        {
            return ValidationResult.Rechazada(MonedaInvalida);
        }

        return ValidationResult.Valida;
    }
}
