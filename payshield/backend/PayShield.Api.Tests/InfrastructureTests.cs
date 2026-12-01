using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PayShield.Api.Infrastructure;

namespace PayShield.Api.Tests;

public class InfrastructureTests
{
    private static DefaultHttpContext NewContext(Guid correlationId, CancellationToken aborted = default)
    {
        var services = new ServiceCollection()
            .AddSingleton<ICorrelationContext>(new CorrelationContext { CorrelationId = correlationId })
            .BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services, RequestAborted = aborted };
        ctx.Response.Body = new MemoryStream();
        return ctx;
    }

    private static async Task<JsonElement> Body(HttpContext ctx)
    {
        ctx.Response.Body.Position = 0;
        return (await JsonDocument.ParseAsync(ctx.Response.Body)).RootElement;
    }

    private readonly ApiExceptionHandler _handler = new(Log.For<ApiExceptionHandler>());

    [Fact]
    public async Task Handler_Validacion_Responde400ConErroresYCorrelationId()
    {
        var id = Guid.NewGuid();
        var ctx = NewContext(id);
        var ex = new RequestValidationException(new Dictionary<string, string[]> { ["page"] = ["mal"] });

        Assert.True(await _handler.TryHandleAsync(ctx, ex, default));

        Assert.Equal(400, ctx.Response.StatusCode);
        Assert.Equal(id.ToString(), ctx.Response.Headers[CorrelationMiddleware.HeaderName]);
        var body = await Body(ctx);
        Assert.Equal("mal", body.GetProperty("errors").GetProperty("page")[0].GetString());
        Assert.Equal(id.ToString(), body.GetProperty("correlationId").GetString());
    }

    [Theory]
    [InlineData(typeof(NotFoundException), 404)]
    [InlineData(typeof(ConflictException), 409)]
    public async Task Handler_ExcepcionesDeNegocio_MapeanASuStatus(Type type, int status)
    {
        var ctx = NewContext(Guid.NewGuid());
        var ex = (Exception)Activator.CreateInstance(type, "detalle")!;

        await _handler.TryHandleAsync(ctx, ex, default);

        Assert.Equal(status, ctx.Response.StatusCode);
        Assert.Equal("detalle", (await Body(ctx)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Handler_ErrorInesperado_Responde500SinFiltrarElMensajeOriginal()
    {
        var ctx = NewContext(Guid.NewGuid());

        await _handler.TryHandleAsync(ctx, new InvalidOperationException("password=secreto"), default);

        Assert.Equal(500, ctx.Response.StatusCode);
        var text = (await Body(ctx)).GetRawText();
        Assert.DoesNotContain("secreto", text);
    }

    [Fact]
    public async Task Handler_ClienteCancelo_Responde499SinCuerpo()
    {
        using var cts = new CancellationTokenSource();
        var ctx = NewContext(Guid.NewGuid(), cts.Token);
        await cts.CancelAsync();

        var handled = await _handler.TryHandleAsync(ctx, new OperationCanceledException(), default);

        Assert.True(handled);
        Assert.Equal(499, ctx.Response.StatusCode);
        Assert.Equal(0, ctx.Response.Body.Length);
    }

    [Fact]
    public async Task Middleware_HeaderGuidValido_SeReutilizaYSeDevuelve()
    {
        var incoming = Guid.NewGuid();
        var correlation = new CorrelationContext();
        var ctx = ContextWith(correlation);
        ctx.Request.Headers[CorrelationMiddleware.HeaderName] = incoming.ToString();
        var nextCalled = false;

        await new CorrelationMiddleware(_ => { nextCalled = true; return Task.CompletedTask; },
            Log.For<CorrelationMiddleware>()).InvokeAsync(ctx);

        Assert.True(nextCalled);
        Assert.Equal(incoming, correlation.CorrelationId);
        Assert.Equal(incoming.ToString(), ctx.Response.Headers[CorrelationMiddleware.HeaderName]);
    }

    [Fact]
    public async Task Middleware_HeaderInvalido_GeneraUnoNuevo()
    {
        var correlation = new CorrelationContext();
        var original = correlation.CorrelationId;
        var ctx = ContextWith(correlation);
        ctx.Request.Headers[CorrelationMiddleware.HeaderName] = "no-es-guid";

        await new CorrelationMiddleware(_ => Task.CompletedTask, Log.For<CorrelationMiddleware>()).InvokeAsync(ctx);

        Assert.Equal(original, correlation.CorrelationId);
        Assert.Equal(original.ToString(), ctx.Response.Headers[CorrelationMiddleware.HeaderName]);
    }

    private static DefaultHttpContext ContextWith(CorrelationContext correlation) => new()
    {
        RequestServices = new ServiceCollection().AddSingleton<ICorrelationContext>(correlation).BuildServiceProvider(),
    };

    [Fact]
    public void CurrentUser_SinHttpContext_EsAnonymous() =>
        Assert.Equal("anonymous", new HttpCurrentUser(new HttpContextAccessor()).Name);

    [Fact]
    public void CurrentUser_Autenticado_DevuelveNombreTruncadoA100()
    {
        var ctx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, new string('u', 150))], "test", ClaimTypes.Name, null)),
        };

        var name = new HttpCurrentUser(new HttpContextAccessor { HttpContext = ctx }).Name;

        Assert.Equal(100, name.Length);
    }

    [Fact]
    public void CurrentUser_SinNombre_EsAnonymous()
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        Assert.Equal("anonymous", new HttpCurrentUser(accessor).Name);
    }
}
