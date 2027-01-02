using Frakeeper.Application;
using Frakeeper.Application.Albums;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Albums;

internal sealed class AlbumLinks(IDbContextFactory<PhotoDbContext> factory) : IAlbumLinks
{
    public async Task<LinkSettings> SettingsAsync(long albumId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Albums.Where(a => a.Id == albumId)
            .Select(a => new LinkSettings(a.Version, a.ShareId, a.SharePasswordHash != null, a.ShareVideos))
            .SingleOrDefaultAsync(ct) ?? throw new LibraryError("missing", 404);
    }

    public async Task<LinkSettings> ChangeAsync(long albumId, long version, Guid? shareId, string? passwordHash,
        bool includeVideos, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var album = await db.Albums.SingleOrDefaultAsync(a => a.Id == albumId, ct) ?? throw new LibraryError("missing", 404);
        if (album.Version != version) throw new LibraryError("versionConflict", 409);
        album.ShareId = shareId;
        album.SharePasswordHash = shareId == null ? null : passwordHash;
        album.ShareVideos = shareId != null && includeVideos;
        album.Version++;
        await db.SaveChangesAsync(ct);
        return new(album.Version, album.ShareId, album.SharePasswordHash != null, album.ShareVideos);
    }

    public async Task<LinkAccess> AccessAsync(Guid shareId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Albums.Where(a => a.ShareId == shareId)
            .Select(a => new LinkAccess(a.SharePasswordHash, a.ShareVideos))
            .SingleOrDefaultAsync(ct) ?? throw new LibraryError("missing", 404);
    }

    // Resolve only the pinned or currently displayed asset. No other version of the shot
    // is reachable from a link, including via a guessed media ID.
    private static IQueryable<Slide> Slides(PhotoDbContext db, Guid shareId) =>
        from item in db.AlbumItems
        where item.Album.ShareId == shareId
        join capture in db.Captures on item.CaptureId equals capture.Id
        let chosen = item.AssetId ?? capture.DisplayAssetId ?? capture.Assets
            .Where(a => a.File.Kind != MediaKind.Xmp)
            .OrderByDescending(a => a.File.HasPreview)
            .ThenByDescending(a => a.File.Kind == MediaKind.Jpeg)
            .ThenByDescending(a => a.File.Kind == MediaKind.Heif)
            .ThenBy(a => a.Id).Select(a => a.Id).First()
        join asset in db.Assets on chosen equals asset.Id
        where asset.File.Kind != MediaKind.Xmp
        select new Slide
        {
            Position = item.Position, AssetId = asset.Id, Cover = item.CaptureId == item.Album.CoverId,
            Video = asset.File.Kind == MediaKind.Video,
            CanPlay = item.Album.ShareVideos && asset.File.Kind == MediaKind.Video
        };

    private sealed class Slide
    {
        public int Position { get; init; }
        public long AssetId { get; init; }
        public bool Cover { get; init; }
        public bool Video { get; init; }
        public bool CanPlay { get; init; }
    }

    public async Task<PublishedAlbum> ReadAsync(Guid shareId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var name = await db.Albums.Where(a => a.ShareId == shareId).Select(a => a.Name).SingleOrDefaultAsync(ct)
            ?? throw new LibraryError("missing", 404);
        var items = await Slides(db, shareId).OrderBy(x => x.Position).ToListAsync(ct);
        return new(name, items.FirstOrDefault(x => x.Cover)?.Position,
            items.Select(x => new PublishedItem(x.Position, x.Video, x.CanPlay)).ToArray());
    }

    public async Task<long> ResolveAsync(Guid shareId, int position, bool video, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await Slides(db, shareId).Where(x => x.Position == position && (!video || x.CanPlay))
            .Select(x => (long?)x.AssetId).SingleOrDefaultAsync(ct) ?? throw new LibraryError("missing", 404);
    }
}
