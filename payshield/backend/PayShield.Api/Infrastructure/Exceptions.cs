namespace PayShield.Api.Infrastructure;

public sealed class NotFoundException(string message) : Exception(message);

public sealed class ConflictException(string message) : Exception(message);

public sealed class RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("Uno o más parámetros no son válidos.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>Acumula errores de validación y los lanza juntos.</summary>
public sealed class ValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = [];

    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list))
        {
            list = [];
            _errors[field] = list;
        }

        list.Add(message);
    }

    public void ThrowIfAny()
    {
        if (_errors.Count > 0)
        {
            throw new RequestValidationException(
                _errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        }
    }
}
