namespace BatchPagos.Models;

/// <summary>Resultado de parsear una línea: <see cref="Transaccion"/> válida o <see cref="LineaInvalida"/>.</summary>
public abstract record ParsedLine
{
    private protected ParsedLine() { }
}

public sealed record TransaccionLeida(int LineNumber, Transaccion Transaccion) : ParsedLine;

public sealed record LineaInvalida(int LineNumber, string Motivo) : ParsedLine;
