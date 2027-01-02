using Frakeeper.Application;
using Frakeeper.Application.Import;
using Frakeeper.Application.Sources;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Jobs;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Import;

internal sealed class Imports(IDbContextFactory<PhotoDbContext> factory, IPlanRegistry registry, StorageLayout storage, IObjectStore objects,
    TimeProvider clock, JobQueue queue) : IImports
{
    public async Task<BatchResponse> StartAsync(Guid token, Guid requestId, CancellationToken ct)
    {
        if (token == Guid.Empty || requestId == Guid.Empty) throw new LibraryError("invalidRequest");
        return await SubmitAsync(token, requestId, null, ct);
    }

    internal async Task<BatchResponse> SubmitAsync(Guid token, Guid requestId, ImportPlan? automatic, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Check the durable idempotency key before looking for a volatile preview after a restart.
        var existing = await db.Batches.AsNoTracking().SingleOrDefaultAsync(x => x.RequestId == requestId, ct);
        if (existing != null)
        {
            if (existing.PlanId != token) throw new LibraryError("requestConflict", 409);
            await tx.CommitAsync(ct);
            return await GetAsync(existing.Id, ct);
        }
        var plan = automatic ?? registry.Get(token);
        var source = storage.Source(plan.Intake.SourceId);
        if (plan.Intake.Mode == ImportMode.Move && !source.AllowMove) throw new LibraryError("modeDenied", 403);
        var batch = new ImportBatch
        {
            RequestId = requestId,
            PlanId = token,
            SourceId = source.Id,
            Folder = plan.Intake.Path,
            Mode = plan.Intake.Mode,
            ObjectStoreId = plan.Intake.Mode == ImportMode.Copy ? objects.Id : null,
            Created = clock.GetUtcNow().ToUnixTimeMilliseconds(),
            Total = plan.Entries.Count,
            Automatic = automatic != null,
            BackupRequired = storage.Backup != null && plan.Intake.Mode != ImportMode.Index
        };
        db.Batches.Add(batch);
        var jobs = new List<WorkItem>();
        // Queue still images first so a long opening video cannot block the first usable previews.
        foreach (var item in plan.Entries.OrderBy(e => e.File.Kind == MediaKind.Video))
        {
            var f = item.File;
            var folder = f.Path.Contains('/') ? f.Path[..f.Path.LastIndexOf('/')] : "";
            var receipt = new Receipt
            {
                Batch = batch,
                SourceId = source.Id,
                Path = f.Path,
                Modified = f.Modified,
                Hash = f.Hash,
                Kind = f.Kind,
                Bytes = f.Bytes,
                Facts = f.Facts,
                Destination = item.Destination,
                FamilyKey = folder + "/" + ArchiveLayout.Key(ArchiveLayout.Family(Path.GetFileName(f.Path)))
            };
            db.Receipts.Add(receipt);
            if (item.Action == PlanAction.Skip)
            {
                receipt.State = ReceiptState.Skipped;
                receipt.Issue = f.Reason;
                batch.Skipped++;
                batch.Done++;
            }
            else
            {
                var job = new WorkItem { Kind = WorkKind.Import, Receipt = receipt };
                jobs.Add(job);
                db.Jobs.Add(job);
            }
        }
        batch.State = jobs.Count == 0 ? BatchState.Completed : BatchState.Queued;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        foreach (var job in jobs) queue.Signal(job.Id, job.Kind);
        return await GetAsync(batch.Id, ct);
    }

    public async Task<IReadOnlyList<BatchResponse>> ListAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.Batches.AsNoTracking().OrderByDescending(b => b.Id).Take(100).ToListAsync(ct);
        var ids = rows.Select(b => b.Id).ToArray();
        var counts = await db.Receipts.Where(r => ids.Contains(r.BatchId) && r.CaptureId != null)
            .GroupBy(r => r.BatchId).Select(g => new { g.Key, Count = g.Select(x => x.CaptureId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return rows.Select(row => Summary(row, counts.GetValueOrDefault(row.Id), [])).ToList();
    }

    public async Task<BatchResponse> GetAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.Id == id, ct)
            ?? throw new LibraryError("batchMissing", 404);
        var captured = await db.Receipts.Where(r => r.BatchId == id && r.CaptureId != null)
            .Select(r => r.CaptureId).Distinct().CountAsync(ct);
        var issues = await db.Receipts.Where(r => r.BatchId == id && r.Issue != null)
            .OrderByDescending(r => r.State == ReceiptState.Failed).ThenBy(r => r.Id)
            .Select(r => new ImportIssue(r.Path, r.Issue!)).Take(500).ToArrayAsync(ct);
        return Summary(batch, captured, issues);
    }

    public async Task<BatchResponse> RetryAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var batch = await db.Batches.SingleOrDefaultAsync(b => b.Id == id, ct)
            ?? throw new LibraryError("batchMissing", 404);
        if (batch.State != BatchState.Failed) throw new LibraryError("notFailed", 409);
        var jobs = await db.Jobs.Include(j => j.Receipt).Where(j => j.Receipt != null &&
            j.Receipt.BatchId == id && j.State == JobState.Failed).ToArrayAsync(ct);
        foreach (var job in jobs)
        {
            var r = job.Receipt!;
            job.State = JobState.Waiting;
            job.Attempts = 0;
            job.Due = 0;
            job.Issue = r.Issue = null;
            r.State = r.FileId == null ? ReceiptState.Waiting : ReceiptState.Committed;
        }
        batch.Done -= jobs.Length;
        batch.Failed -= jobs.Length;
        batch.State = BatchState.Queued;
        batch.Version++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        foreach (var job in jobs) queue.Signal(job.Id, job.Kind);
        return await GetAsync(id, ct);
    }

    private static BatchResponse Summary(ImportBatch b, int captures, IReadOnlyList<ImportIssue> issues) =>
        new(b.Id, b.SourceId, b.Folder, b.Mode, b.State, DateTimeOffset.FromUnixTimeMilliseconds(b.Created),
            b.Total, b.Done, b.Added, b.Duplicates, b.Skipped, b.Failed, captures, issues, b.Version);
}
