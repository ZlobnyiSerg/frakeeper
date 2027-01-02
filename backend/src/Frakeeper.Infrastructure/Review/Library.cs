using System.Globalization;
using Frakeeper.Application;
using Frakeeper.Application.Review;
using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Media;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Review;

/// <summary>Project only a bounded window, with a fixed set of queries regardless of grid size.</summary>
internal static class Cards
{
    internal static async Task<Dictionary<long, CaptureResponse>> LoadAsync(PhotoDbContext db, long[] ids,
        CancellationToken ct, IReadOnlyDictionary<long, long>? pins = null)
    {
        if (ids.Length == 0) return [];
        var shots = await db.Captures.AsNoTracking().Where(c => ids.Contains(c.Id)).Select(c => new
        {
            c.Id,
            c.Name,
            c.Captured,
            c.Facts,
            c.Camera,
            c.Lens,
            c.FocalLength,
            c.DisplayAssetId,
            c.Score,
            c.Suggested,
            c.OwnerVerdict,
            c.Stars,
            c.Version,
            c.GroupId,
            GroupKind = c.Group == null ? null : (GroupKind?)c.Group.Kind,
            GroupSize = c.Group == null ? 0 : c.Group.Members.Count,
            Leader = c.Group != null && (c.Group.LeaderId ?? c.Group.SuggestedId) == c.Id
        }).ToListAsync(ct);
        var extras = shots.Select(c => c.DisplayAssetId).OfType<long>().Concat(pins?.Values ?? []).Distinct().ToArray();
        var assets = await db.Assets.Where(a => ids.Contains(a.CaptureId) || extras.Contains(a.Id)).Select(a => new
        {
            a.Id,
            a.CaptureId,
            a.File.Kind,
            a.File.HasPreview,
            a.File.OriginalName
        }).ToListAsync(ct);
        var tags = await db.Tags.Where(t => ids.Contains(t.CaptureId)).OrderBy(t => t.Name)
            .Select(t => new { t.CaptureId, t.Name }).ToListAsync(ct);
        var tagsById = tags.ToLookup(t => t.CaptureId, t => t.Name);
        var own = assets.ToLookup(a => a.CaptureId);
        var byAsset = assets.ToDictionary(a => a.Id);
        var result = new Dictionary<long, CaptureResponse>();
        foreach (var c in shots)
        {
            var preferred = pins != null && pins.TryGetValue(c.Id, out var pinned) ? pinned : c.DisplayAssetId;
            var media = preferred is long id && byAsset.TryGetValue(id, out var pinnedAsset) ? pinnedAsset :
                own[c.Id].Where(x => x.Kind != MediaKind.Xmp).OrderByDescending(x => x.HasPreview)
                    .ThenByDescending(x => x.Kind == MediaKind.Jpeg).ThenByDescending(x => x.Kind == MediaKind.Heif)
                    .ThenBy(x => x.Id).First();
            result[c.Id] = new(c.Id, c.Name, c.Captured, c.Facts.Offset, c.Camera, c.Lens, c.FocalLength,
                media.Id, media.HasPreview, own[c.Id].Select(x => x.Kind).Distinct().Order().ToArray(),
                media.Kind == MediaKind.Video, c.Score, c.OwnerVerdict ?? c.Suggested, c.OwnerVerdict != null,
                c.Stars, tagsById[c.Id].ToArray(), c.GroupId, c.GroupKind, c.GroupSize, c.Leader, c.Version);
        }
        return result;
    }
}

internal sealed class Library(IDbContextFactory<PhotoDbContext> factory, FileAccessService access,
    StorageLayout storage) : ILibrary
{
    public async Task<PageResponse> ReadAsync(GridFilter filter, CancellationToken ct)
    {
        if (filter.Limit is < 1 or > 120 || filter.Search?.Length > 120 || filter.Tag?.Length > 64 ||
            filter.Camera?.Length > 200) throw new LibraryError("invalidFilter");
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Captures.AsNoTracking();
        if (filter.Day == "undated") query = query.Where(c => c.Day == null);
        else if (filter.Day != null)
        {
            if (!DateOnly.TryParseExact(filter.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new LibraryError("invalidFilter");
            query = query.Where(c => c.Day == filter.Day);
        }
        if (filter.Camera != null) query = query.Where(c => c.Camera == filter.Camera);
        if (filter.Tag != null) query = query.Where(c => c.Tags.Any(t => t.Name == filter.Tag));
        if (filter.Verdict is { } verdict)
        {
            if (!Enum.IsDefined(verdict)) throw new LibraryError("invalidFilter");
            query = query.Where(c => (c.OwnerVerdict ?? c.Suggested) == verdict);
        }
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var text = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(c => c.Name.ToLower().Contains(text) ||
                (c.Camera != null && c.Camera.ToLower().Contains(text)) ||
                (c.Lens != null && c.Lens.ToLower().Contains(text)) || c.Tags.Any(t => t.Name.ToLower().Contains(text)));
        }
        if (filter.Grouped) query = query.Where(c => c.GroupId != null);
        if (filter.BatchId != null)
            query = query.Where(c => db.Receipts.Any(r => r.BatchId == filter.BatchId && r.CaptureId == c.Id));
        if (filter.After != null)
        {
            var pair = filter.After.Split('-');
            if (pair.Length != 2 || !long.TryParse(pair[0], out var ticks) || !long.TryParse(pair[1], out var id)
                || ticks < 0 || id < 1) throw new LibraryError("invalidCursor");
            query = query.Where(c => c.CaptureTicks < ticks || (c.CaptureTicks == ticks && c.Id < id));
        }

        var cursor = await query.OrderByDescending(c => c.CaptureTicks).ThenByDescending(c => c.Id)
            .Select(c => new { c.Id, c.CaptureTicks }).Take(filter.Limit + 1).ToListAsync(ct);
        string? next = null;
        if (cursor.Count > filter.Limit)
        {
            cursor.RemoveAt(filter.Limit);
            next = $"{cursor[^1].CaptureTicks}-{cursor[^1].Id}";
        }
        var ids = cursor.Select(c => c.Id).ToArray();
        var cards = await Cards.LoadAsync(db, ids, ct);
        return new(ids.Select(id => cards[id]).ToArray(), next);
    }

    public async Task<CaptureDetailResponse> DetailAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var shot = await db.Captures.AsNoTracking().AsSplitQuery().Include(c => c.Assets)
            .ThenInclude(a => a.File).ThenInclude(f => f.Locations)
            .SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new LibraryError("missing", 404);
        var relations = await db.Variants.Where(r => (r.LeftId == id || r.RightId == id) &&
                r.State != RelationState.Dismissed)
            .OrderBy(r => r.Id).Select(r => new { r.Id, Other = r.LeftId == id ? r.RightId : r.LeftId, r.State }).Take(100).ToListAsync(ct);
        long[] members = shot.GroupId == null ? [] : await db.Captures.Where(c => c.GroupId == shot.GroupId)
            .OrderBy(c => c.CaptureTicks).ThenBy(c => c.Id).Select(c => c.Id).ToArrayAsync(ct);
        var ids = relations.Select(r => r.Other).Concat(members).Append(id).Distinct().ToArray();
        var cards = await Cards.LoadAsync(db, ids, ct);
        var primary = shot.PrimaryAssetId ?? shot.Assets.OrderByDescending(a => a.File.Kind == MediaKind.Raw)
            .ThenBy(a => a.File.Kind == MediaKind.Xmp).ThenBy(a => a.Id).First().Id;
        var assets = new List<AssetResponse>();
        foreach (var a in shot.Assets.OrderBy(a => a.File.Kind))
        {
            var f = a.File;
            var available = await access.LocateAsync(f, ct);
            var loc = available ?? f.Locations.OrderBy(l => l.SourceId != null).ThenBy(l => l.Id).First();
            var facts = f.Facts;
            assets.Add(new AssetResponse(a.Id, f.Kind, f.OriginalName, loc.Path, loc.SourceId == null,
                loc.SourceId ?? (loc.ObjectStoreId == null ? "library" : "s3"), available != null, f.Bytes, facts.Width, facts.Height, facts.Codec,
                facts.Duration, f.Replica, f.Issue, f.HasPreview, a.Id == primary));
        }
        var canUndo = await db.Decisions.AnyAsync(d => d.CaptureId == id && !d.Undone, ct);
        var fileIds = shot.Assets.Select(a => a.FileId).ToArray();
        var metric = await db.Analyses.AsNoTracking().Where(m => fileIds.Contains(m.FileId))
            .OrderByDescending(m => m.File.Kind == MediaKind.Jpeg).ThenByDescending(m => m.File.Kind == MediaKind.Heif)
            .FirstOrDefaultAsync(ct);
        var sourceIds = await db.Receipts.Where(r => r.CaptureId == id).Select(r => r.SourceId).Distinct().ToListAsync(ct);
        var sources = sourceIds.Select(s => storage.Sources.FirstOrDefault(x => x.Id == s)?.Name ?? s).ToArray();
        return new(cards[id], assets.ToArray(), shot.Reasons.Split(',', StringSplitOptions.RemoveEmptyEntries),
            metric?.Sharpness, metric?.Clipping, shot.Facts.Iso, shot.Facts.Aperture, shot.Facts.Shutter,
            shot.Facts.DateSource, canUndo,
            relations.Select(r => new VariantResponse(r.Id, cards[r.Other], r.State)).ToArray(),
            members.Select(member => cards[member]).ToArray(), sources);
    }
}
