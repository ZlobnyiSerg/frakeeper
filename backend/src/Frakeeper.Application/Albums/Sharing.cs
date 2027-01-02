namespace Frakeeper.Application.Albums;

public sealed record LinkSettings(long Version, Guid? ShareId, bool PasswordProtected, bool IncludeVideos);
public sealed record LinkAccess(string? PasswordHash, bool IncludeVideos);
public sealed record PublishedItem(int Position, bool Video, bool CanPlay);
public sealed record PublishedAlbum(string Name, int? Cover, PublishedItem[] Items);

public interface IAlbumLinks
{
    Task<LinkSettings> SettingsAsync(long albumId, CancellationToken ct);
    Task<LinkSettings> ChangeAsync(long albumId, long version, Guid? shareId, string? passwordHash, bool includeVideos, CancellationToken ct);
    Task<LinkAccess> AccessAsync(Guid shareId, CancellationToken ct);
    Task<PublishedAlbum> ReadAsync(Guid shareId, CancellationToken ct);
    Task<long> ResolveAsync(Guid shareId, int position, bool video, CancellationToken ct);
}
