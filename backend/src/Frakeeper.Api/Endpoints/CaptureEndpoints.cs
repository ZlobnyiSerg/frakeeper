using System.ComponentModel.DataAnnotations;
using Frakeeper.Application.Review;
using Frakeeper.Domain.Review;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frakeeper.Api.Endpoints;

internal static class CaptureEndpoints
{
    public static void MapCaptures(this WebApplication app)
    {
        var api = app.MapGroup("/api").WithTags("Library").RequireAuthorization();
        var captures = api.MapGroup("/captures");
        captures.MapGet("", Page).WithName("BrowseCaptures").WithSummary("Browse the local timeline")
            .WithDescription("Descending camera-local time. Supply the returned cursor to read the next page.")
            .ProducesProblem(400);
        captures.MapGet("/{id:long}", async (long id, ILibrary library, CancellationToken ct) =>
                TypedResults.Ok(await library.DetailAsync(id, ct)))
            .WithName("GetCapture").WithSummary("Inspect a capture")
            .WithDescription("Includes original files, related images, analysis and review state.").ProducesProblem(404);
        captures.MapPut("/{id:long}/decision", Decide).WithName("EditCapture")
            .WithSummary("Apply a manual decision")
            .WithDescription("Changes only supplied fields. Use Auto to return to the algorithm's recommendation.")
            .ProducesValidationProblem().ProducesProblem(404).ProducesProblem(409);
        captures.MapPost("/{id:long}/undo", async (long id, IReview service, ILibrary library, CancellationToken ct) =>
        {
            await service.UndoAsync(id, ct);
            return TypedResults.Ok(await library.DetailAsync(id, ct));
        }).WithName("UndoChoice").WithSummary("Undo the last manual choice")
            .WithDescription("Restore the previous state for this capture without touching the files.").ProducesProblem(409);
        captures.MapPost("/{id:long}/reanalyze", async (long id, IReview service, CancellationToken ct) =>
        {
            await service.AnalyzeAsync(id, ct);
            return TypedResults.Accepted($"/api/captures/{id}");
        }).WithName("AnalyzeCapture").WithSummary("Queue a fresh analysis")
            .WithDescription("Recompute derived previews and technical metrics, preserving owner choices.").ProducesProblem(404);

        api.MapPut("/variants/{id:long}", async (long id, VariantRequest request, IReview service, CancellationToken ct) =>
        {
            await service.LinkAsync(id, request.State, ct);
            return TypedResults.NoContent();
        }).WithName("SetVariant").WithSummary("Confirm or dismiss a suggested version")
            .WithDescription("Changes the catalogue relationship only.").ProducesProblem(400).ProducesProblem(404);
        api.MapPost("/groups", async (GroupRequest request, IReview service, CancellationToken ct) =>
        {
            await service.GroupAsync(request.Ids, ct);
            return TypedResults.NoContent();
        }).WithName("CombineShots").WithSummary("Group selected captures")
            .WithDescription("Create a manual series from two to one hundred shots.").ProducesValidationProblem();
        api.MapDelete("/groups/{id:long}", async (long id, IReview service, CancellationToken ct) =>
        {
            await service.SplitAsync(id, ct);
            return TypedResults.NoContent();
        }).WithName("SplitShots").WithSummary("Separate a series")
            .WithDescription("Keep the separated captures independent on subsequent analysis.").ProducesProblem(404);
    }

    private static async Task<Ok<PageResponse>> Page([AsParameters] LibraryQuery request,
        ILibrary library, CancellationToken ct)
    {
        var filter = new GridFilter(request.Day, request.Camera, request.Tag, request.Verdict, request.Search,
            request.After, request.Limit ?? 60, request.BatchId, request.Grouped == true);
        return TypedResults.Ok(await library.ReadAsync(filter, ct));
    }

    private static async Task<Ok<CaptureDetailResponse>> Decide(long id, DecisionRequest request,
        IReview service, ILibrary library, CancellationToken ct)
    {
        await service.EditAsync(id, new EditChoice(request.Version, request.Stars, request.Tags, request.Verdict,
            request.PrimaryAssetId, request.DisplayAssetId, request.MakeLeader), ct);
        return TypedResults.Ok(await library.DetailAsync(id, ct));
    }
}

/// <summary>Optional page filters. Day accepts a local ISO date or undated.</summary>
public sealed record LibraryQuery(string? Day, string? Camera, string? Tag, Verdict? Verdict, string? Search,
    string? After, int? Limit, long? BatchId, bool? Grouped);

/// <summary>Optimistic manual decision. Omitted values remain unchanged.</summary>
public sealed record DecisionRequest
{
    public required long Version { get; init; }
    [Range(0, 5)] public int? Stars { get; init; }
    public string[]? Tags { get; init; }
    public string? Verdict { get; init; }
    public long? PrimaryAssetId { get; init; }
    public long? DisplayAssetId { get; init; }
    public bool MakeLeader { get; init; }
}

/// <summary>Owner confirmation or dismissal of a visual relationship.</summary>
public sealed record VariantRequest
{
    public required RelationState State { get; init; }
}

/// <summary>Distinct captures selected for a manual group.</summary>
public sealed record GroupRequest
{
    [Required, MinLength(2), MaxLength(100)] public required long[] Ids { get; init; }
}
