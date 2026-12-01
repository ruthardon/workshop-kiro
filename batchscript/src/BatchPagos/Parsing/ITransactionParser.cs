using BatchPagos.Models;
namespace BatchPagos.Parsing;
/// <summary>Parser_Transacciones y Pretty_Printer.</summary>
public interface ITransactionParser
{
    /// <summary>Convierte una línea de datos en <see cref="TransaccionLeida"/> o <see cref="LineaInvalida"/>. Nunca lanza por datos malformados.</summary>
    ParsedLine Parse(string rawLine, int lineNumber);

    /// <summary>Pretty_Printer: genera la línea CSV de una <see cref="Transaccion"/>.</summary>
    string Format(Transaccion transaccion);
}
