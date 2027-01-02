using Frakeeper.Application;
using Frakeeper.Application.Albums;
using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Review;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Albums;

internal sealed class AlbumService(IDbContextFactory<PhotoDbContext> factory) : IAlbums
{
    public async Task<IReadOnlyList<AlbumResponse>> ListAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var albums = await db.Albums.AsNoTracking().OrderByDescending(a => a.Id)
            .Select(a => new
            {
                a.Id,
                a.Name,
                a.Version,
                a.CoverId,
                Shared = a.ShareId != null,
                PasswordProtected = a.SharePasswordHash != null,
                a.Items.Count,
                Pin = a.Items.Where(i => i.CaptureId == a.CoverId).Select(i => i.AssetId).FirstOrDefault()
            })
            .ToListAsync(ct);
        var covers = albums.Where(a => a.CoverId != null && a.Pin == null)
            .Select(a => a.CoverId!.Value).Distinct().ToArray();
        var cards = await Cards.LoadAsync(db, covers, ct);
        return albums.Select(a => new AlbumResponse(a.Id, a.Name, a.Version, a.Count, a.CoverId,
            a.Pin ?? (a.CoverId is long cover ? cards[cover].AssetId : null), a.Shared, a.PasswordProtected)).ToList();
    }

    public async Task<AlbumDetailResponse> GetAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var album = await db.Albums.AsNoTracking().Include(a => a.Items).SingleOrDefaultAsync(a => a.Id == id, ct)
            ?? throw new LibraryError("missing", 404);
        var ids = album.Items.Select(item => item.CaptureId).ToArray();
        var pins = album.Items.Where(i => i.AssetId != null).ToDictionary(i => i.CaptureId, i => i.AssetId!.Value);
        var cards = await Cards.LoadAsync(db, ids, ct, pins);
        var items = album.Items.OrderBy(item => item.Position)
            .Select(item => new AlbumItemResponse(cards[item.CaptureId], item.AssetId)).ToArray();
        var header = new AlbumResponse(album.Id, album.Name, album.Version, items.Length, album.CoverId,
            album.CoverId is long cover ? cards[cover].AssetId : null, album.ShareId != null, album.SharePasswordHash != null);
        return new(header, items);
    }

    public async Task<AlbumDetailResponse> CreateAsync(string name, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var album = new Album { Name = ValidateName(name) };
        db.Albums.Add(album);
        await db.SaveChangesAsync(ct);
        return new(new AlbumResponse(album.Id, album.Name, album.Version, 0, null, null), []);
    }

    public async Task<AlbumDetailResponse> EditAsync(long id, EditAlbum edit, CancellationToken ct)
    {
        if (edit.Items.Length > 2000 || edit.Items.Any(x => x == null)) throw new LibraryError("invalidSelection");
        var ids = edit.Items.Select(i => i.CaptureId).Distinct().ToArray();
        if (ids.Length != edit.Items.Length || (edit.CoverId is long cover && !ids.Contains(cover)))
            throw new LibraryError("invalidSelection");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var album = await db.Albums.Include(a => a.Items).SingleOrDefaultAsync(a => a.Id == id, ct)
            ?? throw new LibraryError("missing", 404);
        if (album.Version != edit.Version) throw new LibraryError("versionConflict", 409);
        if (await db.Captures.CountAsync(c => ids.Contains(c.Id), ct) != ids.Length)
            throw new LibraryError("missing", 404);
        var pins = edit.Items.Where(i => i.AssetId != null).Select(i => i.AssetId!.Value).Distinct().ToArray();
        var owner = await db.Assets.Where(a => pins.Contains(a.Id) && a.File.Kind != MediaKind.Xmp)
            .ToDictionaryAsync(a => a.Id, a => a.CaptureId, ct);
        var relations = await db.Variants.Where(v => v.State == RelationState.Confirmed &&
            (ids.Contains(v.LeftId) || ids.Contains(v.RightId))).Select(v => new { v.LeftId, v.RightId }).ToListAsync(ct);
        var linked = relations.Select(r => (r.LeftId, r.RightId)).ToHashSet();
        album.Name = ValidateName(edit.Name);
        album.Version++;
        album.CoverId = edit.CoverId ?? edit.Items.FirstOrDefault()?.CaptureId;
        var previous = album.Items.ToDictionary(i => i.CaptureId);
        for (int position = 0; position < edit.Items.Length; position++)
        {
            var update = edit.Items[position];
            if (!previous.Remove(update.CaptureId, out var item))
            {
                item = new AlbumItem { Album = album, CaptureId = update.CaptureId };
                album.Items.Add(item);
            }
            if (update.AssetId is long pin && item.AssetId != pin &&
                (!owner.TryGetValue(pin, out var other) || (other != update.CaptureId &&
                !linked.Contains((Math.Min(update.CaptureId, other), Math.Max(update.CaptureId, other))))))
                throw new LibraryError("invalidAsset");
            item.AssetId = update.AssetId;
            item.Position = position;
        }
        db.AlbumItems.RemoveRange(previous.Values);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Albums.Where(a => a.Id == id).ExecuteDeleteAsync(ct) == 0)
            throw new LibraryError("missing", 404);
    }

    private static string ValidateName(string name) =>
        string.IsNullOrWhiteSpace(name) || name.Length > 120 || name.Any(char.IsControl)
            ? throw new LibraryError("invalidName") : name.Trim().Normalize();
}
