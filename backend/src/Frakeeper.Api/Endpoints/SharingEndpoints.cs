using System.ComponentModel.DataAnnotations;
using Frakeeper.Api.Security;
using Frakeeper.Application;
using Frakeeper.Application.Albums;
using Frakeeper.Application.Review;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frakeeper.Api.Endpoints;

internal static class SharingEndpoints
{
    internal static void MapSharing(this WebApplication app)
    {
        var owner = app.MapGroup("/api/albums/{id:long}/share").WithTags("Albums").RequireAuthorization();
        owner.MapGet("", async (long id, IAlbumLinks links, GalleryOrigin origin, CancellationToken ct) =>
                TypedResults.Ok(Describe(await links.SettingsAsync(id, ct), origin)))
            .WithName("AlbumAccess").WithSummary("Inspect the current guest link")
            .WithDescription("Only the owner can see the URL and protection settings.").ProducesProblem(404);
        owner.MapPut("", Change).WithName("ChangeAlbumAccess").WithSummary("Create, replace or disable a guest link")
            .WithDescription("Changing access invalidates the previous URL and password sessions. Video access is opt-in.")
            .ProducesValidationProblem().ProducesProblem(404).ProducesProblem(409);

        var guests = app.MapGroup("/api/shared/{shareId:guid}").WithTags("Guest albums");
        guests.MapGet("", Open).WithName("ViewGallery").WithSummary("Open a guest album or its password prompt")
            .WithDescription("A locked album reveals no title, cover or membership.").ProducesProblem(404);
        guests.MapPost("/unlock", Unlock).RequireRateLimiting("album-password")
            .WithName("UnlockGallery").WithSummary("Unlock one guest album")
            .WithDescription("Use the token returned by ViewGallery. The guest cookie expires after eight hours.")
            .ProducesValidationProblem().ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
        guests.MapGet("/{position:int}/preview", async (Guid shareId, int position, HttpContext context,
                IAlbumLinks links, GalleryAccess access, IMediaDelivery media, CancellationToken ct) =>
                await Media(shareId, position, false, context, links, access, media, ct))
            .WithName("GalleryPreview").WithSummary("Open a guest photo or video poster")
            .WithDescription("Resolves the current album position and serves a JPEG without EXIF.")
            .Produces(200, contentType: "image/jpeg").ProducesProblem(403).ProducesProblem(404);
        guests.MapGet("/{position:int}/video", async (Guid shareId, int position, HttpContext context,
                IAlbumLinks links, GalleryAccess access, IMediaDelivery media, CancellationToken ct) =>
                await Media(shareId, position, true, context, links, access, media, ct))
            .WithName("GalleryVideo").WithSummary("Stream an explicitly shared MP4")
            .WithDescription("Available only for a video in an album where the owner allowed original videos.")
            .Produces(200, contentType: "video/mp4").Produces(206).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
    }

    private static ShareResponse Describe(LinkSettings settings, GalleryOrigin origin) =>
        new(settings.Version, settings.ShareId is Guid id ? $"{origin.Public?.GetLeftPart(UriPartial.Authority)}/a/{id:D}" : null,
            settings.PasswordProtected, settings.IncludeVideos);

    private static async Task<Ok<ShareResponse>> Change(long id, ChangeShareRequest request, IAlbumLinks links,
        GalleryOrigin origin, GalleryAccess access, CancellationToken ct)
    {
        var password = request.Password;
        if (!Enum.IsDefined(request.Mode) || (request.Mode == ShareMode.Password
            ? string.IsNullOrWhiteSpace(password) || password.Length < 8 : password != null))
            throw new LibraryError("invalidShare");
        var settings = await links.ChangeAsync(id, request.Version, request.Mode == ShareMode.Private ? null : Guid.NewGuid(),
            password == null ? null : access.Hash(password), request.IncludeVideos, ct);
        return TypedResults.Ok(Describe(settings, origin));
    }

    private static async Task<Ok<GalleryResponse>> Open(Guid shareId, HttpContext context, IAlbumLinks links,
        GalleryAccess access, IAntiforgery forgery, CancellationToken ct)
    {
        var link = await links.AccessAsync(shareId, ct);
        if (link.PasswordHash != null && !access.Unlocked(context, shareId))
            return TypedResults.Ok(new GalleryResponse(true, null, null, [], forgery.GetAndStoreTokens(context).RequestToken));
        var album = await links.ReadAsync(shareId, ct);
        return TypedResults.Ok(new GalleryResponse(false, album.Name, album.Cover, album.Items, null));
    }

    private static async Task<NoContent> Unlock(Guid shareId, UnlockRequest request, HttpContext context,
        IAlbumLinks links, GalleryAccess access, CancellationToken ct)
    {
        var link = await links.AccessAsync(shareId, ct);
        if (link.PasswordHash == null || !access.Accepts(link.PasswordHash, request.Password))
            throw new LibraryError("invalidPassword", 403);
        access.Grant(context, shareId);
        return TypedResults.NoContent();
    }

    private static async Task<FileStreamHttpResult> Media(Guid shareId, int position, bool video, HttpContext context,
        IAlbumLinks links, GalleryAccess access, IMediaDelivery media, CancellationToken ct)
    {
        var link = await links.AccessAsync(shareId, ct);
        if (link.PasswordHash != null && !access.Unlocked(context, shareId)) throw new LibraryError("locked", 403);
        var asset = await links.ResolveAsync(shareId, position, video, ct);
        var content = await media.OpenAsync(asset, !video, ct);
        return TypedResults.Stream(content.Stream, content.ContentType, enableRangeProcessing: video);
    }
}

public enum ShareMode { Private, Link, Password }

/// <summary>Owner choice of guest access. A password is required only in Password mode.</summary>
public sealed record ChangeShareRequest
{
    public required long Version { get; init; }
    public required ShareMode Mode { get; init; }
    [MaxLength(512)] public string? Password { get; init; }
    public bool IncludeVideos { get; init; }
}

/// <summary>Owner-only link and protection state. The saved password is never returned.</summary>
public sealed record ShareResponse(long Version, string? Url, bool PasswordProtected, bool IncludeVideos);

/// <summary>Guest entry form for one protected link.</summary>
public sealed record UnlockRequest
{
    [Required, MaxLength(512)] public required string Password { get; init; }
}

/// <summary>Guest-visible ordered slides. The antiforgery token is needed only for a password prompt.</summary>
public sealed record GalleryResponse(bool Locked, string? Name, int? Cover, PublishedItem[] Items, string? CsrfToken);
