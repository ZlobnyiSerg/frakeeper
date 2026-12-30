using Frakeeper.Application.Import;

namespace Frakeeper.Api.Endpoints;

internal static class StorageEndpoints
{
    public static void MapStorage(this WebApplication app)
    {
        var group = app.MapGroup("/api/storage").WithTags("Storage").RequireAuthorization();
        group.MapPost("/verify", async (IMaintenance storage, CancellationToken ct) =>
        {
            await storage.ScheduleAsync(false, ct);
            return TypedResults.Accepted("/api/stats");
        }).WithName("VerifyStorage").WithSummary("Check managed replicas")
            .WithDescription("Copy missing replicas from verified originals and report damaged copies without replacing them.")
            .ProducesProblem(409);
        group.MapPost("/snapshot", async (IMaintenance storage, CancellationToken ct) =>
        {
            await storage.ScheduleAsync(true, ct);
            return TypedResults.Accepted("/api/stats");
        }).WithName("SnapshotCatalogue").WithSummary("Save a consistent catalogue snapshot")
            .WithDescription("Use the configured backup volume or the local state directory. No originals are embedded.")
            .ProducesProblem(409);
    }
}
