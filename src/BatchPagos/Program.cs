using BatchPagos.Data;
using BatchPagos.Notifications;
using BatchPagos.Options;
using BatchPagos.Parsing;
using BatchPagos.Services;
using BatchPagos.Validation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

const int ExitOk = 0;
const int ExitFailure = 1;
const string ConnectionStringKey = "ConnectionStrings:Postgres";

var builder = Host.CreateApplicationBuilder(args);

// BatchDate: se toma de Batch:BatchDate (appsettings, user-secrets, variable Batch__BatchDate)
// o del argumento --Batch:BatchDate=yyyy-MM-dd. Si no se informa (o llega vacío), se usa la fecha UTC actual.
if (string.IsNullOrWhiteSpace(builder.Configuration["Batch:BatchDate"]))
{
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Batch:BatchDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd")
    });
}

// Fuera de desarrollo local se exige TLS 1.2+ hacia PostgreSQL (Requirement 12.9).
var requireTls = !builder.Environment.IsDevelopment();

builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

// Opciones tipadas validadas al arrancar.
builder.Services.AddSingleton<IValidateOptions<BatchOptions>, BatchOptionsValidator>();
builder.Services.AddOptions<BatchOptions>()
    .BindConfiguration(BatchOptions.SectionName)
    .ValidateOnStart();

// Un único NpgsqlDataSource para todo el proceso (pool de conexiones compartido).
builder.Services.AddSingleton(sp =>
{
    var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Postgres");
    var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
    if (requireTls)
    {
        // Si el modo no es Require/VerifyCA/VerifyFull, se fuerza Require (nunca Disable/Allow/Prefer).
        var csb = dataSourceBuilder.ConnectionStringBuilder;
        if (csb.SslMode is not (SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull))
            csb.SslMode = SslMode.Require;
        // .NET 8 delega la version de TLS al sistema operativo (TLS 1.2+; SSL3/TLS1.0/1.1 deshabilitados por defecto).
        // Npgsql 8 no expone SslProtocols; el servidor debe fijar ssl_min_protocol_version = 'TLSv1.2'.
    }
    return dataSourceBuilder.Build();
});

// Webhook (WebhookOptions + validador + cliente tipado con resiliencia).
builder.Services.AddWebhookNotifier();

// Componentes por interfaz.
builder.Services.AddSingleton<ITransactionParser, TransactionParser>();
builder.Services.AddSingleton<ITransactionValidator, TransactionValidator>();
builder.Services.AddSingleton<ICommissionCalculator, CommissionCalculator>();
builder.Services.AddSingleton<ITransactionRepository, TransactionRepository>();
builder.Services.AddSingleton<ITransactionReader, TransactionReader>();
builder.Services.AddSingleton<IBatchOrchestrator, BatchOrchestrator>();

using var host = builder.Build();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("BatchPagos");
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();

// Secretos obligatorios: se registra solo el nombre de la clave faltante, nunca su valor.
if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Postgres")))
{
    logger.LogCritical("Falta la clave de configuración obligatoria {ConfigKey}", ConnectionStringKey);
    return ExitFailure;
}

try
{
    // Dispara ValidateOnStart (BatchOptions, WebhookOptions: Url y ApiKey).
    await host.StartAsync().ConfigureAwait(false);
}
catch (OptionsValidationException ex)
{
    // Los validadores solo describen claves y reglas, no valores.
    foreach (var failure in ex.Failures)
        logger.LogCritical("Configuración inválida: {Failure}", failure);
    return ExitFailure;
}

var exitCode = ExitOk;
try
{
    var orchestrator = host.Services.GetRequiredService<IBatchOrchestrator>();
    var summary = await orchestrator.RunAsync(lifetime.ApplicationStopping).ConfigureAwait(false);

    if (summary.Status == BatchOrchestrator.StatusDetenidoPorUmbral)
        exitCode = ExitFailure;
    else if (summary.Status == BatchOrchestrator.StatusCancelado)
        logger.LogWarning("Ejecución cancelada de forma ordenada. CorrelationId={CorrelationId}", summary.CorrelationId);
}
catch (BatchInputException ex)
{
    logger.LogCritical(ex, "Entrada del batch inválida. Path={CsvPath}", ex.Path);
    exitCode = ExitFailure;
}
catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested)
{
    logger.LogError("La cancelación no pudo completar el lote en curso de forma ordenada");
    exitCode = ExitFailure;
}
catch (Exception ex)
{
    logger.LogCritical(ex, "Fallo no controlado durante la ejecución del batch");
    exitCode = ExitFailure;
}
finally
{
    await host.StopAsync().ConfigureAwait(false);
}

return exitCode;
