using System.ComponentModel.DataAnnotations;
using Frakeeper.Application.Sources;
using Frakeeper.Domain.Layout;
using Frakeeper.Application.Import;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frakeeper.Api.Endpoints;

internal static class IntakeEndpoints
{
    public static void MapIntake(this WebApplication app)
    {
        var sources = app.MapGroup("/api/sources").WithTags("Sources").RequireAuthorization();
        sources.MapGet("", async (IWatchSettings settings, CancellationToken ct) =>
            TypedResults.Ok(await settings.SourcesAsync(ct))).WithName("ListSources").WithSummary("List configured sources")
            .WithDescription("Returns logical root IDs and availability without exposing host paths.");
        sources.MapPut("/{id}/watch", async (string id, WatchRequest request, IWatchSettings settings, CancellationToken ct) =>
            TypedResults.Ok(await settings.UpdateAsync(id, request.Enabled, request.Mode, ct)))
            .WithName("SetWatch").WithSummary("Change folder monitoring")
            .WithDescription("Apply a policy to an entire source. Move requires an explicit allowlist at startup.")
            .ProducesProblem(403).ProducesProblem(404);
        sources.MapGet("/{id}/folders", (string id, string? path, ISourceBrowser browser, CancellationToken ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return TypedResults.Ok(browser.Browse(id, path ?? ""));
        }).WithName("GetFolders").WithSummary("Browse a source")
            .WithDescription("List immediate subfolders. Use an empty path for the root. Links are excluded.")
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);

        var imports = app.MapGroup("/api/imports").WithTags("Imports").RequireAuthorization();
        imports.MapPost("/preview", Preview).WithName("PreviewImport")
            .WithSummary("Inspect a folder and plan the import")
            .WithDescription("Returns a short-lived token and the proposed layout. No originals are copied or removed.")
            .ProducesValidationProblem().ProducesProblem(403).ProducesProblem(409).ProducesProblem(413);
    }

    private static async Task<Ok<PreviewResponse>> Preview(PreviewRequest request, ISourceBrowser browser,
        IPlanRegistry registry, CancellationToken ct)
    {
        var plan = await browser.PreviewAsync(new Intake(request.SourceId, request.Path, request.Mode), ct);
        return TypedResults.Ok(new PreviewResponse(registry.Remember(plan), plan.Entries.Select(item =>
        {
            var file = item.File;
            var facts = file.Facts;
            return new PlanItemResponse(file.Path, file.Kind, file.Bytes, facts.Captured, facts.Offset,
                facts.DateSource, facts.Camera, item.Destination, item.Action,
                file.Reason ?? facts.Issue ?? (facts.Captured == null ? "undated" : null));
        }).ToArray()));
    }
}

/// <summary>Watch an entire source with an explicit policy.</summary>
public sealed record WatchRequest
{
    public required bool Enabled { get; init; }
    public required ImportMode Mode { get; init; }
}

/// <summary>Source ID, relative folder and explicit import policy for a preview.</summary>
public sealed record PreviewRequest
{
    [Required, MaxLength(48)]
    public required string SourceId { get; init; }
    [Required(AllowEmptyStrings = true), MaxLength(4096)]
    public string Path { get; init; } = "";
    public ImportMode Mode { get; init; } = ImportMode.Copy;
}

/// <summary>Proposed archive location and camera-local clock reading for a single source entry.</summary>
public sealed record PlanItemResponse(string Path, MediaKind? Kind, long Bytes, string? Captured, string? Offset,
    string? DateSource, string? Camera, string? Destination, PlanAction Action, string? Reason);

/// <summary>Reviewable preview with a server-owned, expiring plan token.</summary>
public sealed record PreviewResponse(Guid Token, PlanItemResponse[] Items);
