using Microsoft.AspNetCore.Mvc;
using PayShield.Api.Contracts;
using PayShield.Api.Services;

namespace PayShield.Api.Endpoints;

public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapPayShieldEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/dashboard/kpis", (IDashboardService service, CancellationToken ct) =>
                service.GetKpisAsync(ct))
            .WithName("GetDashboardKpis");

        api.MapGet("/merchants", (IMerchantService service, CancellationToken ct) =>
                service.ListActiveAsync(ct))
            .WithName("ListMerchants");

        api.MapGet("/batches", (
                [AsParameters] BatchListQuery query, IBatchService service, CancellationToken ct) =>
                service.ListAsync(query, ct))
            .WithName("ListBatches");

        api.MapPost("/batches/{batchId:long}/approve", (
                long batchId, IBatchService service, CancellationToken ct) =>
                service.ApproveAsync(batchId, ct))
            .WithName("ApproveBatch");

        api.MapGet("/transactions", (
                [AsParameters] TransactionListQuery query, ITransactionService service, CancellationToken ct) =>
                service.ListAsync(query, ct))
            .WithName("ListTransactions");

        // Ruta literal "failed": tiene prioridad sobre cualquier ruta con parámetro bajo /transactions.
        api.MapGet("/transactions/failed", (
                [AsParameters] FailedListQuery query, ITransactionService service, CancellationToken ct) =>
                service.ListFailedAsync(query, ct))
            .WithName("ListFailedTransactions");

        api.MapPost("/transactions/failed/{failedId:long}/retry", (
                long failedId, IDlqService service, CancellationToken ct) =>
                service.RetryAsync(failedId, ct))
            .WithName("RetryFailedTransaction");

        return app;
    }
}
