using Npgsql;
using PayShield.Api.Data;
using PayShield.Api.Infrastructure;
using PayShield.Api.Options;
using PayShield.Api.Repositories;
using PayShield.Api.Services;

namespace PayShield.Api;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPayShield(this IServiceCollection services, IConfiguration configuration)
    {
        // La cadena de conexión llega por user-secrets o variable de entorno ConnectionStrings__PayShield.
        var connectionString = configuration.GetConnectionString("PayShield");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Falta ConnectionStrings:PayShield. Configúrela con 'dotnet user-secrets' o la variable ConnectionStrings__PayShield.");
        }

        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();

        services.AddOptions<DlqOptions>()
            .Bind(configuration.GetSection(DlqOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<ICorrelationContext, CorrelationContext>();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddProblemDetails();

        services.AddScoped<IDbSession, DbSession>();

        services.AddScoped<IDashboardRepository, DashboardRepository>();
        services.AddScoped<MerchantRepository>();
        services.AddScoped<IMerchantRepository>(sp => sp.GetRequiredService<MerchantRepository>());
        services.AddScoped<IMerchantRulesRepository>(sp => sp.GetRequiredService<MerchantRepository>());
        services.AddScoped<IBatchRepository, BatchRepository>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<IFailedTransactionRepository, FailedTransactionRepository>();
        services.AddScoped<IAuditRepository, AuditRepository>();

        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IMerchantService, MerchantService>();
        services.AddScoped<IBatchService, BatchService>();
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<IDlqService, DlqService>();

        return services;
    }
}
