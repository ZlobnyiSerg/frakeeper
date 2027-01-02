namespace Frakeeper.Application.Albums;

/// <summary>Owner view of an album, its resolved cover and guest access state.</summary>
public sealed record AlbumResponse(long Id, string Name, long Version, int Count, long? CoverId, long? CoverAssetId,
    bool Shared = false, bool PasswordProtected = false);

/// <summary>One shot at its album position with a live or pinned display version.</summary>
public sealed record AlbumItemResponse(Review.CaptureResponse Capture, long? AssetId);

/// <summary>A private ordered selection, separate from the files on disk.</summary>
public sealed record AlbumDetailResponse(AlbumResponse Album, AlbumItemResponse[] Items);

public sealed record AlbumPlacement(long CaptureId, long? AssetId);
public sealed record EditAlbum(string Name, long Version, long? CoverId, AlbumPlacement[] Items);

public interface IAlbums
{
    Task<IReadOnlyList<AlbumResponse>> ListAsync(CancellationToken ct);
    Task<AlbumDetailResponse> GetAsync(long id, CancellationToken ct);
    Task<AlbumDetailResponse> CreateAsync(string name, CancellationToken ct);
    Task<AlbumDetailResponse> EditAsync(long id, EditAlbum edit, CancellationToken ct);
    Task DeleteAsync(long id, CancellationToken ct);
}
