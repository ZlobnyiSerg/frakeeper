using Frakeeper.Application.Import;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frakeeper.Api.Endpoints;

internal static class BatchEndpoints
{
    public static void MapBatches(this WebApplication app)
    {
        var imports = app.MapGroup("/api/imports").WithTags("Imports").RequireAuthorization();
        imports.MapPost("", Start).WithName("StartImport").WithSummary("Queue a reviewed preview")
            .WithDescription("A client-generated UUID makes resubmission safe. Reuse it for retries of the same request.")
            .ProducesProblem(400).ProducesProblem(409);
        imports.MapGet("", async (IImports service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)))
            .WithName("ListImports").WithSummary("Show recent imports")
            .WithDescription("Returns the last 100 batches, newest first. Query one batch for its issues.");
        imports.MapGet("/{id:long}", async (long id, IImports service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetAsync(id, ct)))
            .WithName("GetImport").WithSummary("Inspect an import")
            .WithDescription("Read persisted progress and actionable issues after a session or connection change.")
            .ProducesProblem(404);
        imports.MapPost("/{id:long}/retry", async (long id, IImports service, CancellationToken ct) =>
                TypedResults.Accepted($"/api/imports/{id}", await service.RetryAsync(id, ct)))
            .WithName("RetryImport").WithSummary("Retry a failed batch")
            .WithDescription("Only failed jobs are requeued. An already committed copy is reused.")
            .ProducesProblem(404).ProducesProblem(409);
    }

    private static async Task<Accepted<BatchResponse>> Start(StartImportRequest request, IImports service, CancellationToken ct)
    {
        var batch = await service.StartAsync(request.Token, request.RequestId, ct);
        return TypedResults.Accepted($"/api/imports/{batch.Id}", batch);
    }
}

/// <summary>Preview token and a stable UUID generated once for each submission.</summary>
public sealed record StartImportRequest
{
    public required Guid Token { get; init; }
    public required Guid RequestId { get; init; }
}
