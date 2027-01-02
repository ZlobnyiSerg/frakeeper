using Frakeeper.Application.Review;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frakeeper.Api.Endpoints;

internal static class MediaEndpoints
{
    public static void MapMedia(this WebApplication app)
    {
        var media = app.MapGroup("/api/media").WithTags("Media").RequireAuthorization();
        media.MapGet("/{id:long}/preview", async (long id, IMediaDelivery service, CancellationToken ct) =>
        {
            var content = await service.OpenAsync(id, true, ct);
            return TypedResults.Stream(content.Stream, content.ContentType);
        }).WithName("GetPreview").WithSummary("Open a metadata-free JPEG preview")
            .WithDescription("An evicted thumbnail is queued for regeneration. No private path is needed.")
            .Produces(200, contentType: "image/jpeg").ProducesProblem(404);
        media.MapGet("/{id:long}/original", Original).WithName("GetOriginal")
            .WithSummary("Open a verified original").WithDescription("Stream JPEG and video, or download HEIF, RAW or XMP. Ranges are supported.")
            .Produces(200, null, "application/octet-stream", "video/mp4", "image/jpeg")
            .Produces(206).ProducesProblem(404).ProducesProblem(409);
    }

    private static async Task<FileStreamHttpResult> Original(long id, IMediaDelivery service, CancellationToken ct)
    {
        var content = await service.OpenAsync(id, false, ct);
        return TypedResults.Stream(content.Stream, content.ContentType, content.DownloadName, enableRangeProcessing: true);
    }
}
