using System.Text.Json;
using Frakeeper.Application;
using Frakeeper.Application.Review;
using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Review;

internal sealed class ReviewService(IDbContextFactory<PhotoDbContext> factory, AnalysisQueue analysis,
    TimeProvider clock) : IReview
{
    private static Choice Current(Capture c) => new(c.Stars, c.OwnerVerdict, c.Tags.Select(t => t.Name).Order().ToArray(),
        c.PrimaryAssetId, c.DisplayAssetId, c.GroupId, c.Group?.LeaderId);

    private static Task<Capture> TrackedAsync(PhotoDbContext db, long id, CancellationToken ct) =>
        RequireAsync(db.Captures.Include(c => c.Group).Include(c => c.Tags).SingleOrDefaultAsync(c => c.Id == id, ct));

    private static async Task<Capture> RequireAsync(Task<Capture?> query) =>
        await query ?? throw new LibraryError("missing", 404);

    public async Task EditAsync(long id, EditChoice edit, CancellationToken ct)
    {
        if (edit.Stars is < 0 or > 5 || edit.Tags?.Length > 30 ||
            edit.Tags?.Any(t => string.IsNullOrWhiteSpace(t) || t.Length > 64 || t.Any(char.IsControl)) == true)
            throw new LibraryError("invalidChoice");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var capture = await TrackedAsync(db, id, ct);
        if (edit.Version != capture.Version) throw new LibraryError("versionConflict", 409);
        var before = Current(capture);
        if (edit.PrimaryAssetId is long primary)
        {
            await ValidateAssetAsync(db, id, primary, false, ct);
            capture.PrimaryAssetId = primary;
        }
        if (edit.DisplayAssetId is long display)
        {
            await ValidateAssetAsync(db, id, display, true, ct);
            capture.DisplayAssetId = display;
        }
        if (edit.Tags != null)
            ReplaceTags(capture, edit.Tags.Select(t => t.Trim().Normalize()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        if (edit.Stars is int stars) capture.Stars = stars;
        if (edit.Verdict != null)
        {
            if (edit.Verdict == "Auto") capture.OwnerVerdict = null;
            else if (Enum.TryParse<Verdict>(edit.Verdict, out var verdict) && verdict.ToString() == edit.Verdict &&
                Enum.IsDefined(verdict)) capture.OwnerVerdict = verdict;
            else throw new LibraryError("invalidChoice");
        }
        if (edit.MakeLeader)
        {
            var group = capture.Group ?? throw new LibraryError("groupMissing", 409);
            group.LeaderId = id;
            await InvalidatePeersAsync(db, capture, ct);
        }
        db.Decisions.Add(new Decision
        {
            CaptureId = id,
            Before = JsonSerializer.Serialize(before),
            ChangedLeader = edit.MakeLeader,
            At = clock.GetUtcNow().ToUnixTimeMilliseconds()
        });
        capture.Version++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task InvalidatePeersAsync(PhotoDbContext db, Capture capture, CancellationToken ct)
    {
        await db.Captures.Where(c => c.GroupId == capture.GroupId && c.Id != capture.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.Version, c => c.Version + 1), ct);
    }

    private static void ReplaceTags(Capture capture, string[] tags)
    {
        capture.Tags.RemoveAll(t => !tags.Contains(t.Name));
        foreach (var tag in tags)
            if (capture.Tags.All(t => t.Name != tag)) capture.Tags.Add(new CaptureTag { Capture = capture, Name = tag });
    }

    private static async Task ValidateAssetAsync(PhotoDbContext db, long id, long assetId, bool variants, CancellationToken ct)
    {
        var shot = await db.Assets.Where(a => a.Id == assetId && a.File.Kind != MediaKind.Xmp)
            .Select(a => (long?)a.CaptureId).SingleOrDefaultAsync(ct);
        if (shot == id) return;
        if (variants && shot != null && await db.Variants.AnyAsync(v => v.State == RelationState.Confirmed &&
            ((v.LeftId == id && v.RightId == shot) || (v.RightId == id && v.LeftId == shot)), ct)) return;
        throw new LibraryError("invalidAsset");
    }

    public async Task UndoAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var capture = await TrackedAsync(db, id, ct);
        var edit = await db.Decisions.Where(d => d.CaptureId == id && !d.Undone)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(ct) ?? throw new LibraryError("nothingToUndo", 409);
        var saved = JsonSerializer.Deserialize<Choice>(edit.Before)!;
        if (edit.ChangedLeader && capture.Group != null && saved.GroupId == capture.GroupId && capture.Group.LeaderId == id)
        {
            capture.Group.LeaderId = saved.LeaderId;
            await InvalidatePeersAsync(db, capture, ct);
        }
        if (saved.DisplayAssetId.HasValue)
        {
            try { await ValidateAssetAsync(db, id, saved.DisplayAssetId.Value, true, ct); }
            catch (LibraryError) { saved = saved with { DisplayAssetId = null }; }
        }
        capture.PrimaryAssetId = saved.PrimaryAssetId;
        capture.DisplayAssetId = saved.DisplayAssetId;
        capture.Stars = saved.Stars;
        capture.OwnerVerdict = saved.Verdict;
        ReplaceTags(capture, saved.Tags);
        capture.Version++;
        edit.Undone = true;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AnalyzeAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = await db.Assets.Where(a => a.CaptureId == id && a.File.Kind != MediaKind.Xmp)
            .Select(a => a.FileId).ToArrayAsync(ct);
        if (ids.Length == 0) throw new LibraryError("missing", 404);
        await analysis.EnqueueAsync(ids, ct);
    }

    public async Task LinkAsync(long relationId, RelationState state, CancellationToken ct)
    {
        if (state is not (RelationState.Confirmed or RelationState.Dismissed)) throw new LibraryError("invalidChoice");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var variant = await db.Variants.SingleOrDefaultAsync(v => v.Id == relationId, ct)
            ?? throw new LibraryError("missing", 404);
        variant.State = state;
        var affected = await db.Captures.Include(c => c.Assets)
            .Where(c => c.Id == variant.LeftId || c.Id == variant.RightId).ToArrayAsync(ct);
        foreach (var shot in affected)
        {
            var other = affected.Single(c => c.Id != shot.Id);
            if (state == RelationState.Dismissed && other.Assets.Any(a => a.Id == shot.DisplayAssetId))
                shot.DisplayAssetId = null;
            shot.Version++;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task GroupAsync(long[] ids, CancellationToken ct)
    {
        if (ids.Length is < 2 or > 100 || ids.Distinct().Count() != ids.Length) throw new LibraryError("invalidSelection");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var selected = await db.Captures.Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        if (selected.Count != ids.Length) throw new LibraryError("missing", 404);
        var oldIds = selected.Select(c => c.GroupId).OfType<long>().Distinct().ToArray();
        var oldGroups = await db.Groups.Include(g => g.Members).Where(g => oldIds.Contains(g.Id)).ToListAsync(ct);
        foreach (var old in oldGroups)
        {
            var remaining = old.Members.Where(c => !ids.Contains(c.Id)).ToList();
            if (remaining.Count < 2)
            {
                foreach (var item in remaining) Separate(item);
                db.Groups.Remove(old);
            }
            else
            {
                old.Manual = true;
                if (old.LeaderId.HasValue && ids.Contains(old.LeaderId.Value)) old.LeaderId = null;
                if (old.SuggestedId.HasValue && ids.Contains(old.SuggestedId.Value)) old.SuggestedId = null;
                foreach (var item in remaining) item.Version++;
            }
        }
        var group = new ShotGroup { Manual = true, Kind = GroupKind.Uncertain };
        db.Groups.Add(group);
        foreach (var item in selected)
        {
            item.Group = group;
            item.BlockAutomaticGroup = false;
            item.Version++;
        }
        await AnalysisQueue.ScheduleGroupingAsync(db, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task SplitAsync(long groupId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var group = await db.Groups.Include(g => g.Members).SingleOrDefaultAsync(g => g.Id == groupId, ct)
            ?? throw new LibraryError("groupMissing", 404);
        foreach (var member in group.Members.ToArray()) Separate(member);
        db.Groups.Remove(group);
        await AnalysisQueue.ScheduleGroupingAsync(db, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static void Separate(Capture member)
    {
        member.Group = null;
        member.GroupId = null;
        member.BlockAutomaticGroup = true;
        member.Version++;
    }
}
