using System.Globalization;
using Frakeeper.Application;
using Frakeeper.Application.Import;
using Frakeeper.Application.Stats;
using Frakeeper.Domain.Review;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Jobs;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Stats;

internal sealed class Overview(IDbContextFactory<PhotoDbContext> factory, StorageLayout storage) : IOverview
{
    public async Task<SettingsResponse> ReadAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return new(await db.Settings.Select(s => s.BurstGapSeconds).SingleAsync(ct));
    }

    public async Task<SettingsResponse> UpdateAsync(double seconds, CancellationToken ct)
    {
        if (!double.IsFinite(seconds) || seconds is < .1 or > 10) throw new LibraryError("invalidGap");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var settings = await db.Settings.SingleAsync(ct);
        settings.BurstGapSeconds = seconds;
        await AnalysisQueue.ScheduleGroupingAsync(db, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(seconds);
    }

    public async Task<StatsResponse> StatsAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var counts = await db.Captures.GroupBy(c => 1).Select(g => new
        {
            Captures = g.Count(),
            Undated = g.Count(c => c.Day == null),
            Manual = g.Count(c => c.OwnerVerdict != null),
            Selected = g.Count(c => (c.OwnerVerdict ?? c.Suggested) == Verdict.Pick ||
                (c.OwnerVerdict ?? c.Suggested) == Verdict.Highlight)
        }).SingleOrDefaultAsync(ct);
        var files = await db.Files.GroupBy(f => 1).Select(g => new
        {
            Files = g.Count(),
            Bytes = g.Sum(f => f.Bytes),
            Verified = g.Count(f => f.Replica == ReplicaState.Verified),
            Issues = g.Count(f => f.Replica == ReplicaState.Missing || f.Replica == ReplicaState.Damaged ||
                f.Replica == ReplicaState.Offline)
        }).SingleOrDefaultAsync(ct);
        var jobs = await db.Jobs.Where(j => j.State != JobState.Done).GroupBy(j => j.State)
            .Select(g => new { State = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.State, x => x.Count, ct);
        var cameras = await db.Captures.Where(c => c.Camera != null).GroupBy(c => c.Camera)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => new Bucket(g.Key!, g.Count())).ToArrayAsync(ct);
        var focal = await db.Captures.Where(c => c.FocalLength != null).GroupBy(c => c.FocalLength)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => new { Length = g.Key, Count = g.Count() }).ToArrayAsync(ct);
        var lengths = focal.Select(g => new Bucket(g.Length!.Value.ToString("0.#", CultureInfo.InvariantCulture), g.Count)).ToArray();
        var names = await db.Tags.Select(t => t.Name).Distinct().Order().ToArrayAsync(ct);
        var settings = await db.Settings.AsNoTracking().SingleAsync(ct);
        var online = storage.Backup != null && StorageLayout.Online(storage.Backup);
        var backup = new BackupResponse(storage.Backup != null, online, files?.Verified ?? 0, files?.Issues ?? 0,
            settings.SnapshotAt is long stamp ? DateTimeOffset.FromUnixTimeMilliseconds(stamp) : null,
            storage.Backup != null && !online ? "backupOffline" : settings.BackupIssue);
        return new(counts?.Captures ?? 0, files?.Files ?? 0, files?.Bytes ?? 0,
            await db.Receipts.CountAsync(r => r.Duplicate && r.State == ReceiptState.Done, ct),
            jobs.GetValueOrDefault(JobState.Waiting) + jobs.GetValueOrDefault(JobState.Running),
            jobs.GetValueOrDefault(JobState.Failed), counts?.Selected ?? 0, counts?.Manual ?? 0,
            await db.Groups.CountAsync(ct), counts?.Undated ?? 0, cameras, lengths, names, backup);
    }
}
