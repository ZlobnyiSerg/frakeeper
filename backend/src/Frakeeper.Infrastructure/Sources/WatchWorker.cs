using System.Collections.Concurrent;
using Frakeeper.Application;
using Frakeeper.Application.Import;
using Frakeeper.Application.Sources;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Import;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Frakeeper.Infrastructure.Sources;

internal sealed class Watches(StorageLayout storage, IDbContextFactory<PhotoDbContext> factory,
    WatchEvents events) : IWatchSettings
{
    public async Task<IReadOnlyList<SourceResponse>> SourcesAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var policies = await db.Watches.AsNoTracking().ToDictionaryAsync(x => x.SourceId, ct);
        return storage.Sources.Select(s =>
        {
            var policy = policies.GetValueOrDefault(s.Id);
            var online = StorageLayout.Online(s.Root);
            return new SourceResponse(s.Id, s.Name, online, policy?.Enabled ?? false, policy?.Mode ?? ImportMode.Copy,
                s.AllowMove, policy?.LastScan is long at ? DateTimeOffset.FromUnixTimeMilliseconds(at) : null,
                !online ? "offline" : policy?.Issue, storage.Options.S3 != null);
        }).ToArray();
    }

    public async Task<SourceResponse> UpdateAsync(string id, bool enabled, ImportMode mode, CancellationToken ct)
    {
        var source = storage.Source(id);
        if (!Enum.IsDefined(mode) || (mode == ImportMode.Move && !source.AllowMove))
            throw new LibraryError("modeDenied", 403);
        await using var db = await factory.CreateDbContextAsync(ct);
        var policy = await db.Watches.SingleOrDefaultAsync(w => w.SourceId == id, ct);
        if (policy == null)
        {
            policy = new WatchPolicy { SourceId = id };
            db.Watches.Add(policy);
        }
        policy.Enabled = enabled;
        policy.Mode = mode;
        policy.Issue = null;
        await db.SaveChangesAsync(ct);
        events.Wake(id);
        return (await SourcesAsync(ct)).Single(s => s.Id == id);
    }
}

internal sealed class WatchEvents
{
    private readonly ConcurrentDictionary<string, byte> dirty = new();
    public void Wake(string id) => dirty[id] = 1;
    public bool Take(string id) => dirty.TryRemove(id, out _);
}

internal sealed class WatchWorker(StorageLayout storage, ICatalogueRuntime runtime, IDbContextFactory<PhotoDbContext> factory,
    TimeProvider clock, SourceBrowser scanner, Imports imports, WatchEvents events, ILogger<WatchWorker> logger) : BackgroundService
{
    private readonly Dictionary<string, FileSystemWatcher> watchers = [];
    private readonly Dictionary<string, DateTimeOffset> due = [];
    private readonly Dictionary<string, Dictionary<string, Stamp>> pending = [];
    private sealed record Stamp(long Bytes, long Modified, DateTimeOffset FirstSeen);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!runtime.Ready) return;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
            do
            {
                try { await TickAsync(ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning("Watch discovery will retry ({Type})", ex.GetType().Name);
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { foreach (var watcher in watchers.Values) watcher.Dispose(); }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var active = await db.Watches.AsNoTracking().Where(w => w.Enabled).ToListAsync(ct);
        foreach (var source in storage.Sources)
        {
            var id = source.Id;
            var policy = active.FirstOrDefault(x => x.SourceId == id);
            if (policy == null)
            {
                if (watchers.Remove(id, out var watch)) watch.Dispose();
                pending.Remove(id);
                due.Remove(id);
                continue;
            }
            if (!events.Take(id) && due.GetValueOrDefault(id) > clock.GetUtcNow()) continue;
            due[id] = clock.GetUtcNow().AddSeconds(storage.Options.RescanSeconds);
            string? issue = null;
            try
            {
                if (!StorageLayout.Online(source.Root))
                {
                    if (watchers.Remove(id, out var watch)) watch.Dispose();
                    pending.Remove(id);
                    throw new LibraryError("offline");
                }
                if (storage.Options.UseFileSystemWatcher) Attach(source);
                await ScanAsync(source, policy.Mode, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                issue = ex is LibraryError error ? error.Code : "inaccessible";
                logger.LogWarning("Source scan will retry ({Code})", issue);
            }
            var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
            await db.Watches.Where(w => w.SourceId == id && w.Enabled && w.Mode == policy.Mode)
                .ExecuteUpdateAsync(setters => setters.SetProperty(w => w.LastScan, now).SetProperty(w => w.Issue, issue), ct);
        }
    }

    private void Attach(SourceRoot source)
    {
        var id = source.Id;
        if (watchers.ContainsKey(id)) return;
        try
        {
            var watch = new FileSystemWatcher(source.Root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite
            };
            watch.Created += (_, _) => events.Wake(id);
            watch.Changed += (_, _) => events.Wake(id);
            watch.Renamed += (_, _) => events.Wake(id);
            watch.Error += (_, _) => events.Wake(id);
            watch.EnableRaisingEvents = true;
            watchers[id] = watch;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            logger.LogWarning("File notifications unavailable. Using periodic scans.");
        }
    }

    private async Task ScanAsync(SourceRoot source, ImportMode mode, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var id = source.Id;
        await using var db = await factory.CreateDbContextAsync(ct);
        var known = await db.Receipts.Where(r => r.SourceId == id && r.Batch.Mode == mode &&
                r.State != ReceiptState.Skipped && r.Hash != null)
            .Select(r => new { r.Path, r.Modified, r.Bytes }).Distinct().ToListAsync(ct);
        var stamps = known.Select(r => (r.Path, r.Modified, r.Bytes)).ToHashSet();
        var last = pending.GetValueOrDefault(id) ?? [];
        var next = new Dictionary<string, Stamp>();
        var interval = TimeSpan.FromSeconds(storage.Options.StableSeconds);
        bool Ready(string path, FileInfo file)
        {
            if (file.Name.StartsWith('.') || file.Length == 0 || ArchiveLayout.Identify(file.Name) == null)
                return false;
            var modified = file.LastWriteTimeUtc.Ticks;
            if (stamps.Contains((path, modified, file.Length))) return false;
            var stamp = last.GetValueOrDefault(path);
            if (stamp == null || stamp.Bytes != file.Length || stamp.Modified != modified)
                stamp = new Stamp(file.Length, modified, now);
            next[path] = stamp;
            return now - stamp.FirstSeen >= interval;
        }
        var plan = await scanner.ScanAsync(new Intake(id, "", mode), Ready, ct);
        var ready = plan.Entries.Where(x => x.Action != PlanAction.Skip).ToArray();
        if (ready.Length > 0)
        {
            if (!await db.Watches.AnyAsync(x => x.SourceId == id && x.Enabled && x.Mode == mode, ct)) return;
            await imports.SubmitAsync(Guid.NewGuid(), Guid.NewGuid(), new ImportPlan(plan.Intake, ready), ct);
            foreach (var item in ready) next.Remove(item.File.Path);
        }
        pending[id] = next;
        if (next.Values.Any(s => now - s.FirstSeen < interval) ||
            plan.Entries.Any(e => e.File.Reason == "unstable")) due[id] = now + interval;
        if (plan.Entries.FirstOrDefault(e => e.File.Reason is "inaccessible" or "invalidMedia") is { } problem)
            throw new LibraryError(problem.File.Reason!);
    }
}
