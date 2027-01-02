using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Review;

/// <summary>Coalesce completed measurements into one pass. Human groups and decisions have priority.</summary>
internal sealed class RegroupJob(IDbContextFactory<PhotoDbContext> factory) : IJobHandler
{
    public bool Supports(WorkKind kind) => kind == WorkKind.Regroup;

    public async Task RunAsync(WorkItem job, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var settings = await db.Settings.AsNoTracking().SingleAsync(ct);
        var measurements = await (from a in db.Assets
                                  join m in db.Analyses on a.FileId equals m.FileId
                                  select new { a.CaptureId, a.File.Kind, m.Sharpness, m.Clipping, m.Score, m.Fingerprint }).ToListAsync(ct);
        var quality = measurements.GroupBy(m => m.CaptureId).ToDictionary(g => g.Key, g =>
        {
            var m = g.OrderByDescending(row => row.Kind == MediaKind.Jpeg)
                .ThenByDescending(row => row.Kind == MediaKind.Heif).First();
            return new Metrics(m.Sharpness, m.Clipping, m.Score, m.Fingerprint);
        });

        var groups = await db.Groups.ToListAsync(ct);
        var shots = await db.Captures.OrderBy(c => c.CaptureTicks).ThenBy(c => c.Id).ToListAsync(ct);
        var frames = shots.Where(c => quality.ContainsKey(c.Id)).Select(c =>
            new Frame(c.Id, c.CaptureTicks, c.Facts, quality[c.Id], c.Name)).ToArray();
        var byId = shots.ToDictionary(c => c.Id);
        var assigned = new HashSet<long>();

        foreach (var manual in groups.Where(g => g.Manual || g.LeaderId != null))
        {
            var members = manual.Members.Where(c => quality.ContainsKey(c.Id)).Select(c =>
                new Frame(c.Id, c.CaptureTicks, c.Facts, quality[c.Id], c.Name)).ToList();
            if (members.Count > 1) Apply(manual, Selection.Rank(members));
            foreach (var item in manual.Members) assigned.Add(item.Id);
        }

        var automatic = groups.Where(g => !g.Manual && g.LeaderId == null)
            .ToDictionary(g => MemberKey(g.Members.Select(c => c.Id)));
        foreach (var series in Selection.Find(frames.Where(f => !assigned.Contains(f.Id) &&
                     !byId[f.Id].BlockAutomaticGroup), settings.BurstGapSeconds))
        {
            ct.ThrowIfCancellationRequested();
            var key = MemberKey(series.Frames.Select(f => f.Id));
            if (!automatic.Remove(key, out var group))
            {
                group = new ShotGroup();
                db.Groups.Add(group);
            }
            Apply(group, series);
        }
        foreach (var item in shots.Where(c => !assigned.Contains(c.Id)))
        {
            item.Group = null;
            item.GroupId = null;
            if (quality.TryGetValue(item.Id, out var metrics))
            {
                var frame = new Frame(item.Id, item.CaptureTicks, item.Facts, metrics, item.Name);
                SetAdvice(item, metrics, Selection.Recommend(frame, null));
            }
        }
        db.Groups.RemoveRange(automatic.Values);
        await SuggestVariantsAsync(db, frames, ct);
        db.ChangeTracker.DetectChanges();
        foreach (var entry in db.ChangeTracker.Entries<Capture>().Where(e => e.State == EntityState.Modified))
            entry.Entity.Version++;
        await db.SaveChangesAsync(ct);

        void Apply(ShotGroup group, Series series)
        {
            group.Kind = series.Kind;
            group.SuggestedId = series.SuggestedId;
            foreach (var frame in series.Frames)
            {
                var capture = byId[frame.Id];
                assigned.Add(capture.Id);
                capture.Group = group;
                SetAdvice(capture, frame.Quality, Selection.Recommend(frame, series));
            }
        }
    }

    private static void SetAdvice(Capture capture, Metrics metrics, Advice advice)
    {
        capture.Score = metrics.Score;
        capture.Suggested = advice.Verdict;
        capture.Reasons = string.Join(',', advice.Reasons);
    }

    private static string MemberKey(IEnumerable<long> ids) => string.Join(',', ids.Order());

    private static async Task SuggestVariantsAsync(PhotoDbContext db, Frame[] frames, CancellationToken ct)
    {
        var existing = await db.Variants.Select(r => new { r.LeftId, r.RightId }).ToListAsync(ct);
        var seen = existing.Select(x => (x.LeftId, x.RightId)).ToHashSet();
        // One time bucket for simultaneous versions, another for conventional edit suffixes.
        var byTime = frames.Where(f => f.Ticks > 0).GroupBy(f => f.Ticks).Select(g => g.AsEnumerable());
        var byName = frames.GroupBy(f => ArchiveLayout.Key(ArchiveLayout.Family(f.Name)).Split('-')[0])
            .Select(g => g.AsEnumerable());
        foreach (var group in byTime.Concat(byName))
        {
            ct.ThrowIfCancellationRequested();
            var list = group.Take(65).ToList();
            if (list.Count is < 2 or > 64) continue;
            for (var i = 0; i < list.Count; i++)
                for (var j = i + 1; j < list.Count; j++)
                {
                    var a = list[i];
                    var b = list[j];
                    if (!Selection.IsVariant(a, b)) continue;
                    var pair = (Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id));
                    if (seen.Add(pair)) db.Variants.Add(new Variant { LeftId = pair.Item1, RightId = pair.Item2 });
                }
        }
    }
}
