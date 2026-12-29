namespace Frakeeper.Api.Endpoints;

internal static class HealthEndpoints
{
    public static void MapHealth(this WebApplication app)
    {
        app.MapGet("/api/health", (CancellationToken cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return TypedResults.Ok(new HealthResponse("ok"));
        })
        .WithName("GetHealth")
        .WithSummary("Check that the Frakeeper API is running")
        .WithDescription("Reports process liveness without accessing the photo library.")
        .Produces<HealthResponse>();
    }
}

/// <summary>Reports the availability of the HTTP process.</summary>
public sealed record HealthResponse(string Status);
