using Frakeeper.Application.Import;
using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;

namespace Frakeeper.Application.Review;

/// <summary>One shot in a grid, with resolved display and owner choices.</summary>
public sealed record CaptureResponse(long Id, string Name, string? Captured, string? Offset, string? Camera,
    string? Lens, double? FocalLength, long AssetId, bool HasPreview, MediaKind[] Kinds, bool Video, int? Score,
    Verdict Verdict, bool Manual, int Stars, string[] Tags, long? GroupId, GroupKind? GroupKind, int GroupSize,
    bool Leader, long Version);

/// <summary>One version of an original, with relative location and replica state.</summary>
public sealed record AssetResponse(long Id, MediaKind Kind, string Name, string Path, bool Managed, string SourceId,
    bool Available, long Bytes, int? Width, int? Height, string? Codec, double? Duration, ReplicaState Replica,
    string? Issue, bool HasPreview, bool Primary);

/// <summary>A possible or confirmed visual relationship, independent of exact identity.</summary>
public sealed record VariantResponse(long Id, CaptureResponse Other, RelationState State);

/// <summary>Capture detail with sources, decisions, analysis and series membership.</summary>
public sealed record CaptureDetailResponse(CaptureResponse Capture, AssetResponse[] Assets, string[] Reasons,
    double? Sharpness, double? Clipping, int? Iso, double? Aperture, double? Shutter, string? DateSource,
    bool CanUndo, VariantResponse[] Variants, CaptureResponse[] Members, string[] Sources);

/// <summary>One cursor window of the local photo library.</summary>
public sealed record PageResponse(CaptureResponse[] Items, string? Next);

public sealed record GridFilter(string? Day, string? Camera, string? Tag, Verdict? Verdict, string? Search,
    string? After, int Limit, long? BatchId, bool Grouped);

public sealed record EditChoice(long Version, int? Stars, string[]? Tags, string? Verdict,
    long? PrimaryAssetId, long? DisplayAssetId, bool MakeLeader);

public interface ILibrary
{
    Task<PageResponse> ReadAsync(GridFilter filter, CancellationToken ct);
    Task<CaptureDetailResponse> DetailAsync(long id, CancellationToken ct);
}

public interface IReview
{
    Task EditAsync(long id, EditChoice edit, CancellationToken ct);
    Task UndoAsync(long id, CancellationToken ct);
    Task AnalyzeAsync(long id, CancellationToken ct);
    Task LinkAsync(long relationId, RelationState state, CancellationToken ct);
    Task GroupAsync(long[] ids, CancellationToken ct);
    Task SplitAsync(long groupId, CancellationToken ct);
}

public sealed record MediaContent(Stream Stream, string ContentType, string? DownloadName = null);

public interface IMediaDelivery
{
    Task<MediaContent> OpenAsync(long id, bool preview, CancellationToken ct);
}

public interface IPhotoAnalyzer
{
    Metrics Evaluate(byte[] grayscale, int width, int height);
}

public sealed class LocalAnalyzer : IPhotoAnalyzer
{
    public Metrics Evaluate(byte[] grayscale, int width, int height) => Quality.Measure(grayscale, width, height);
}
