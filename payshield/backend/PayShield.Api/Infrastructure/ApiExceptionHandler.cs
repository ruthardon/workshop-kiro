using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace PayShield.Api.Infrastructure;

/// <summary>Convierte excepciones en ProblemDetails (RFC 7807) con el CorrelationId.</summary>
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation("Solicitud cancelada por el cliente");
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var problem = exception switch
        {
            RequestValidationException v => new ValidationProblemDetails(v.Errors.ToDictionary(e => e.Key, e => e.Value))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Solicitud inválida",
            },
            NotFoundException n => new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "No encontrado",
                Detail = n.Message,
            },
            ConflictException c => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Conflicto de estado",
                Detail = c.Message,
            },
            _ => new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Error interno",
                Detail = "Ocurrió un error inesperado. Indique el CorrelationId al soporte.",
            },
        };

        if (problem.Status == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Error no controlado");
        }
        else
        {
            logger.LogWarning("Solicitud rechazada: {Title} ({Status})", problem.Title, problem.Status);
        }

        // El handler es singleton: el CorrelationId (scoped) se toma del scope del request.
        var correlation = httpContext.RequestServices.GetRequiredService<ICorrelationContext>();
        problem.Extensions["correlationId"] = correlation.CorrelationId;
        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        httpContext.Response.Headers[CorrelationMiddleware.HeaderName] = correlation.CorrelationId.ToString();
        await httpContext.Response.WriteAsJsonAsync(problem, problem.GetType(), cancellationToken);
        return true;
    }
}
