using System.ComponentModel.DataAnnotations;
using Frakeeper.Application.Albums;
using Frakeeper.Application.Stats;

namespace Frakeeper.Api.Endpoints;

internal static class AlbumEndpoints
{
    public static void MapAlbums(this WebApplication app)
    {
        var group = app.MapGroup("/api/albums").WithTags("Albums").RequireAuthorization();
        group.MapGet("", async (IAlbums albums, CancellationToken ct) => TypedResults.Ok(await albums.ListAsync(ct)))
            .WithName("ListAlbums").WithSummary("List private albums")
            .WithDescription("Includes the current cover and the number of ordered references.");
        group.MapGet("/{id:long}", async (long id, IAlbums albums, CancellationToken ct) =>
                TypedResults.Ok(await albums.GetAsync(id, ct)))
            .WithName("GetAlbum").WithSummary("Open a private album")
            .WithDescription("Pinned versions take priority over the default display versions.").ProducesProblem(404);
        group.MapPost("", async (CreateAlbumRequest request, IAlbums albums, CancellationToken ct) =>
        {
            var detail = await albums.CreateAsync(request.Name, ct);
            return TypedResults.Created($"/api/albums/{detail.Album.Id}", detail);
        }).WithName("CreateAlbum").WithSummary("Create an empty private album")
            .WithDescription("The new album is visible only to the owner.").ProducesValidationProblem();
        group.MapPut("/{id:long}", async (long id, EditAlbumRequest request, IAlbums albums, CancellationToken ct) =>
        {
            var edit = new EditAlbum(request.Name, request.Version, request.CoverId,
                request.Items.Select(item => item == null ? throw new Application.LibraryError("invalidSelection")
                    : new AlbumPlacement(item.CaptureId, item.AssetId)).ToArray());
            return TypedResults.Ok(await albums.EditAsync(id, edit, ct));
        }).WithName("EditAlbum").WithSummary("Set membership, order and cover")
            .WithDescription("Supply all placements in display order. Versions prevent overwriting a concurrent change.")
            .ProducesValidationProblem().ProducesProblem(404).ProducesProblem(409);
        group.MapDelete("/{id:long}", async (long id, IAlbums albums, CancellationToken ct) =>
        {
            await albums.DeleteAsync(id, ct);
            return TypedResults.NoContent();
        }).WithName("DeleteAlbum").WithSummary("Remove an album")
            .WithDescription("Delete only this set of references. Original files are preserved.").ProducesProblem(404);
    }

    public static void MapOverview(this WebApplication app)
    {
        var group = app.MapGroup("/api").WithTags("Overview").RequireAuthorization();
        group.MapGet("/stats", async (IOverview overview, CancellationToken ct) =>
                TypedResults.Ok(await overview.StatsAsync(ct)))
            .WithName("GetStatistics").WithSummary("Inspect catalogue and storage statistics")
            .WithDescription("Counts files separately from shots. Selection and manual counts use shots as the denominator.");
        group.MapGet("/settings", async (IOverview overview, CancellationToken ct) =>
                TypedResults.Ok(await overview.ReadAsync(ct)))
            .WithName("GetSettings").WithSummary("Read review settings")
            .WithDescription("Returns the maximum gap used to detect adjacent shots.");
        group.MapPut("/settings", async (UpdateSettingsRequest request, IOverview overview, CancellationToken ct) =>
                TypedResults.Ok(await overview.UpdateAsync(request.BurstGapSeconds, ct)))
            .WithName("SetSettings").WithSummary("Change the maximum interval between shots")
            .WithDescription("Schedule regrouping without discarding manual choices.").ProducesValidationProblem();
    }
}

/// <summary>Album name for a new selection.</summary>
public sealed record CreateAlbumRequest
{
    [Required, MaxLength(120)] public required string Name { get; init; }
}

/// <summary>Reference to a shot and an optional pinned version.</summary>
public sealed record PlacementRequest
{
    public required long CaptureId { get; init; }
    public long? AssetId { get; init; }
}

/// <summary>Complete ordered album state based on its previously retrieved version.</summary>
public sealed record EditAlbumRequest
{
    [Required, MaxLength(120)] public required string Name { get; init; }
    public required long Version { get; init; }
    public long? CoverId { get; init; }
    [Required, MaxLength(2000)] public required PlacementRequest[] Items { get; init; }
}

/// <summary>Allowed temporal gap in seconds for automatic series.</summary>
public sealed record UpdateSettingsRequest
{
    [Range(0.1, 10.0)] public required double BurstGapSeconds { get; init; }
}
