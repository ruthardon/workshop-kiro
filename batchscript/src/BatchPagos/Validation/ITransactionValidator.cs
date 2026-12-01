using BatchPagos.Models;

namespace BatchPagos.Validation;

/// <summary>Validador_Transacciones: aplica las reglas de negocio sin lanzar excepciones.</summary>
public interface ITransactionValidator
{
    ValidationResult Validate(Transaccion transaccion);
}
