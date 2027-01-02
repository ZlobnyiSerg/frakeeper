using System.Threading.Channels;
using Frakeeper.Application;
using Frakeeper.Application.Import;
using Frakeeper.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Frakeeper.Infrastructure.Jobs;

internal sealed class JobQueue
{
    private static Channel<long> Lane() => Channel.CreateBounded<long>(new BoundedChannelOptions(64)
    {
        SingleReader = true,
        SingleWriter = false
    });

    private readonly Channel<long> storage = Lane();
    private readonly Channel<long> media = Lane();
    public ChannelReader<long> Storage => storage.Reader;
    public ChannelReader<long> Media => media.Reader;
    public void Signal(long id, WorkKind kind) =>
        (kind is WorkKind.Analyze or WorkKind.Regroup ? media : storage).Writer.TryWrite(id);
}

internal interface IJobHandler
{
    bool Supports(WorkKind kind);
    Task RunAsync(WorkItem job, CancellationToken ct);
}

/// <summary>SQLite owns the jobs. The bounded channel is only an in-process wakeup path.</summary>
internal sealed class JobWorker(ICatalogueRuntime runtime, IDbContextFactory<PhotoDbContext> factory,
    TimeProvider clock, JobQueue queue, IEnumerable<IJobHandler> handlers, IProgressPublisher progress,
    ILogger<JobWorker> logger) : BackgroundService
{
    private const int LeaseMs = 60000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!runtime.Ready) return;
        try
        {
            // At most one archive writer and one decoder. Never run two copies of a file concurrently.
            await Task.WhenAll(DispatchAsync(stoppingToken), ConsumeAsync(queue.Storage, stoppingToken),
                ConsumeAsync(queue.Media, stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();

    private async Task DispatchAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        do
        {
            try
            {
                var scanStorage = queue.Storage.Count == 0;
                var scanMedia = queue.Media.Count == 0;
                if (!scanStorage && !scanMedia) continue;
                await using var db = await factory.CreateDbContextAsync(ct);
                var now = Now;
                var query = db.Jobs.Where(j => (j.State == JobState.Waiting && j.Due <= now)
                    || (j.State == JobState.Running && j.LeaseUntil < now));
                if (!scanStorage) query = query.Where(j => j.Kind == WorkKind.Analyze || j.Kind == WorkKind.Regroup);
                if (!scanMedia) query = query.Where(j => j.Kind != WorkKind.Analyze && j.Kind != WorkKind.Regroup);
                var missed = await query.OrderBy(j => j.Id).Select(j => new { j.Id, j.Kind }).Take(64).ToListAsync(ct);
                foreach (var item in missed) queue.Signal(item.Id, item.Kind);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Job discovery will retry ({Type})", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task ConsumeAsync(ChannelReader<long> reader, CancellationToken ct)
    {
        await foreach (var id in reader.ReadAllAsync(ct))
        {
            try
            {
                var job = await ClaimAsync(id, ct);
                if (job != null) await ProcessAsync(job, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // A failed persistence operation must leave its lease recoverable.
                logger.LogWarning("Job {Id} could not record progress ({Type})", id, ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
    }

    private async Task<WorkItem?> ClaimAsync(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var now = Now;
        var lease = Guid.NewGuid();
        var count = await db.Jobs.Where(j => j.Id == id && ((j.State == JobState.Waiting && j.Due <= now) ||
                (j.State == JobState.Running && j.LeaseUntil < now)))
            .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.State, JobState.Running)
                .SetProperty(j => j.LeaseOwner, lease).SetProperty(j => j.LeaseUntil, now + LeaseMs)
                .SetProperty(j => j.Attempts, j => j.Attempts + 1), ct);
        if (count != 1) return null;
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == id, ct);
        if (job.ReceiptId is long receiptId)
        {
            var batch = db.Receipts.Where(r => r.Id == receiptId).Select(r => r.BatchId);
            await db.Batches.Where(b => batch.Contains(b.Id) && b.State == BatchState.Queued)
                .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.State, BatchState.Running)
                    .SetProperty(b => b.Version, b => b.Version + 1), ct);
        }
        return job;
    }

    private async Task ProcessAsync(WorkItem job, CancellationToken ct)
    {
        using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var renewal = RenewAsync(job, run);
        string? failure = null;
        bool retry = false;
        try
        {
            var handler = handlers.Single(x => x.Supports(job.Kind));
            await handler.RunAsync(job, run.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            failure = ex switch
            {
                LibraryError error => error.Code,
                UnauthorizedAccessException => "inaccessible",
                IOException => "storageError",
                _ => "error"
            };
            retry = job.Attempts < 3 && (ex is IOException or DbUpdateException || failure is "offline" or "backupOffline" or "objectStoreOffline");
            logger.LogWarning("Job {Id} ({Kind}) attempt {Attempt} failed: {Code} ({Type})", job.Id, job.Kind,
                job.Attempts, failure, ex.GetType().Name);
        }
        finally
        {
            await run.CancelAsync();
            await renewal;
        }
        await FinishAsync(job, failure, retry, ct);
    }

    private async Task RenewAsync(WorkItem job, CancellationTokenSource run)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(LeaseMs / 3), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(run.Token))
            {
                await using var db = await factory.CreateDbContextAsync(run.Token);
                var until = Now + LeaseMs;
                var count = await db.Jobs.Where(j => j.Id == job.Id && j.LeaseOwner == job.LeaseOwner && j.State == JobState.Running)
                    .ExecuteUpdateAsync(update => update.SetProperty(j => j.LeaseUntil, until), run.Token);
                if (count == 1) continue;
                await run.CancelAsync();
                return;
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch
        {
            await run.CancelAsync();
            throw;
        }
    }

    private async Task FinishAsync(WorkItem claimed, string? failure, bool retry, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await db.Jobs.Include(j => j.Receipt!).ThenInclude(r => r.Batch)
            .SingleOrDefaultAsync(j => j.Id == claimed.Id && j.LeaseOwner == claimed.LeaseOwner, ct);
        if (job == null) return;
        job.LeaseOwner = Guid.Empty;
        job.LeaseUntil = 0;
        job.Issue = failure;
        job.State = retry ? JobState.Waiting : failure == null ? JobState.Done : JobState.Failed;
        job.Due = retry ? Now + 1000 * job.Attempts : 0;
        if (!retry && job.Receipt is { } receipt)
        {
            var batch = receipt.Batch;
            receipt.State = failure == null ? ReceiptState.Done : ReceiptState.Failed;
            receipt.Issue = failure;
            if (failure != null) batch.Failed++;
            else if (receipt.Duplicate) batch.Duplicates++;
            else batch.Added++;
            batch.Done++;
            batch.Version++;
            if (batch.Done == batch.Total) batch.State = batch.Failed > 0 ? BatchState.Failed : BatchState.Completed;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (job.Receipt?.Batch is { } completed)
            await progress.PublishAsync(completed.Id, completed.Version, ct);
    }
}
