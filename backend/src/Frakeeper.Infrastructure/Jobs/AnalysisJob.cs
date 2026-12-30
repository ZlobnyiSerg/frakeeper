using Frakeeper.Application;
using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Media;
using Frakeeper.Infrastructure.Review;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Frakeeper.Infrastructure.Jobs;

internal sealed class AnalysisQueue(IDbContextFactory<PhotoDbContext> factory, JobQueue queue)
{
    internal async Task EnqueueAsync(long[] fileIds, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var pending = await db.Jobs.Where(j => j.Kind == WorkKind.Analyze && j.FileId != null &&
            fileIds.Contains(j.FileId.Value) && (j.State == JobState.Waiting || j.State == JobState.Running))
            .Select(j => j.FileId!.Value).ToListAsync(ct);
        var jobs = fileIds.Except(pending).Select(id => new WorkItem
        {
            Kind = WorkKind.Analyze,
            FileId = id,
            Revision = PreviewRenderer.Revision
        }).ToArray();
        db.Jobs.AddRange(jobs);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        foreach (var job in jobs) queue.Signal(job.Id, job.Kind);
    }

    internal static async Task ScheduleGroupingAsync(PhotoDbContext db, CancellationToken ct)
    {
        var due = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 500;
        if (await db.Jobs.Where(j => j.Kind == WorkKind.Regroup && j.State == JobState.Waiting)
                .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.Due, due), ct) == 0)
            db.Jobs.Add(new WorkItem { Kind = WorkKind.Regroup, Due = due, Revision = PreviewRenderer.Revision });
    }
}

internal sealed class AnalysisJob(IDbContextFactory<PhotoDbContext> factory, FileAccessService files,
    IPreviewRenderer renderer, ILogger<AnalysisJob> logger) : IJobHandler
{
    public bool Supports(WorkKind kind) => kind == WorkKind.Analyze;

    public async Task RunAsync(WorkItem job, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var file = await db.Files.Include(f => f.Locations).SingleAsync(f => f.Id == job.FileId, ct);
        if (file.Kind == MediaKind.Xmp) return;
        var source = await files.LocateAsync(file, ct) ?? throw new LibraryError("offline", 409);
        if (!await FileIntegrity.MatchesAsync(source, file.Hash, file.Bytes, ct)) throw new LibraryError("changed", 409);
        var path = files.PreviewPath(file);
        StorageLayout.CreatePrivate(Path.GetDirectoryName(path)!);
        Metrics? metrics = null;
        try
        {
            metrics = await renderer.RenderAsync(file, source, path, ct);
            file.HasPreview = true;
            file.Issue = file.Facts.Issue;
            files.TrimCache(path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Original bytes remain usable even when a decoder or a native dependency is unavailable.
            file.HasPreview = File.Exists(path);
            file.Issue = file.Facts.Issue ?? "previewUnavailable";
            logger.LogWarning("No derived preview for file {Id} ({Type})", file.Id, ex.GetType().Name);
        }
        file.AnalysisRevision = PreviewRenderer.Revision;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (metrics != null)
        {
            var row = await db.Analyses.SingleOrDefaultAsync(x => x.FileId == file.Id, ct);
            if (row == null)
            {
                row = new Analysis { File = file, Fingerprint = metrics.Fingerprint };
                db.Analyses.Add(row);
            }
            row.Fingerprint = metrics.Fingerprint;
            row.Sharpness = metrics.Sharpness;
            row.Clipping = metrics.Clipping;
            row.Score = metrics.Score;
        }
        await AnalysisQueue.ScheduleGroupingAsync(db, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
