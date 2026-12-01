namespace PayShield.Api.Infrastructure;

public interface ICorrelationContext
{
    Guid CorrelationId { get; }
}

public sealed class CorrelationContext : ICorrelationContext
{
    public Guid CorrelationId { get; set; } = Guid.NewGuid();
}

/// <summary>
/// Toma X-Correlation-Id del request (solo si es un GUID válido), o genera uno nuevo.
/// Lo devuelve en la respuesta y lo agrega como scope de logging estructurado.
/// </summary>
public sealed class CorrelationMiddleware(RequestDelegate next, ILogger<CorrelationMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlation = (CorrelationContext)context.RequestServices.GetRequiredService<ICorrelationContext>();

        if (context.Request.Headers.TryGetValue(HeaderName, out var header)
            && Guid.TryParse(header.ToString(), out var incoming))
        {
            correlation.CorrelationId = incoming;
        }

        context.Response.Headers[HeaderName] = correlation.CorrelationId.ToString();

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlation.CorrelationId }))
        {
            await next(context);
        }
    }
}

public interface ICurrentUser
{
    string Name { get; }
}

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    // Sin autenticación configurada todavía, el usuario queda como "anonymous".
    public string Name => accessor.HttpContext?.User.Identity?.Name is { Length: > 0 } name
        ? name[..Math.Min(name.Length, 100)]
        : "anonymous";
}
