using Frakeeper.Application;
using Frakeeper.Application.Import;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Jobs;
using Frakeeper.Infrastructure.Media;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Import;

internal sealed class ImportJob(IDbContextFactory<PhotoDbContext> factory, StorageLayout storage, IObjectStore objects,
    IVerifiedWriter writer, IReplicaService replicas, IMoveCleanup cleanup, JobQueue queue) : IJobHandler
{
    public bool Supports(WorkKind kind) => kind == WorkKind.Import;

    public async Task RunAsync(WorkItem job, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var receipt = await db.Receipts.Include(r => r.Batch).SingleAsync(r => r.Id == job.ReceiptId, ct);
        var source = storage.Source(receipt.SourceId);
        if (receipt.Batch.Mode == ImportMode.Move && !source.AllowMove) throw new LibraryError("modeDenied", 403);
        if (receipt.Hash == null || receipt.Kind == null) throw new LibraryError("invalidMedia");
        if (receipt.Batch.BackupRequired && storage.Backup == null) throw new LibraryError("backupOffline", 409);
        var index = receipt.Batch.Mode == ImportMode.Index;
        var destination = receipt.Batch.ObjectStoreId;
        if (!index && destination != objects.Id) throw new LibraryError("objectStoreChanged", 409);
        if (!index && destination == null && storage.Options.Library != null && !StorageLayout.Online(storage.Library))
            throw new LibraryError("archiveOffline", 409);
        if (receipt.FileId == null)
        {
            var known = await db.Files.AsNoTracking().Where(f => f.Hash == receipt.Hash)
                .Select(f => new
                {
                    f.Bytes,
                    Managed = f.Locations.Where(l => l.SourceId == null).Select(l => new { l.Path, l.ObjectStoreId }).FirstOrDefault()
                }).SingleOrDefaultAsync(ct);
            if (known != null && known.Bytes != receipt.Bytes) throw new LibraryError("conflict", 409);
            var filePath = StorageLayout.Resolve(source.Root, receipt.Path);
            var recovered = receipt.IntendedPath != null && (destination != null
                ? await objects.MatchesAsync(destination, receipt.Hash, receipt.Bytes, ct)
                : await FileIntegrity.MatchesAsync(StorageLayout.Resolve(storage.Library, receipt.IntendedPath),
                    receipt.Hash, receipt.Bytes, ct));
            if (!recovered)
            {
                if (!StorageLayout.Online(source.Root)) throw new LibraryError("offline", 409);
                if (!FileIntegrity.SameStamp(filePath, receipt.Bytes, receipt.Modified)) throw new LibraryError("changed", 409);
            }

            var managed = known?.Managed?.Path;
            var store = known?.Managed?.ObjectStoreId;
            var duplicate = index ? known != null : managed != null;
            if (index || managed != null)
            {
                if (!await FileIntegrity.MatchesAsync(filePath, receipt.Hash, receipt.Bytes, ct))
                    throw new LibraryError("changed", 409);
                if (!index && managed != null && !(store != null
                    ? await objects.MatchesAsync(store, receipt.Hash, receipt.Bytes, ct)
                    : await FileIntegrity.MatchesAsync(StorageLayout.Resolve(storage.Library, managed), receipt.Hash, receipt.Bytes, ct)))
                    throw new LibraryError("damaged", 409);
            }
            else
            {
                if (receipt.IntendedPath == null)
                {
                    receipt.IntendedPath = await ReserveAsync(db, receipt, ct);
                    await db.SaveChangesAsync(ct);
                }
                managed = receipt.IntendedPath;
                store = destination;
                if (store == null)
                    await writer.CopyAsync(filePath, storage.Library, managed, receipt.Nonce, receipt.Hash, receipt.Bytes, ct);
                else if (!recovered)
                    await objects.UploadAsync(store, filePath, receipt.Hash, receipt.Bytes, ct);
                if (!recovered && !FileIntegrity.SameStamp(filePath, receipt.Bytes, receipt.Modified))
                    throw new LibraryError("changed", 409);
            }
            await CommitAsync(db, receipt, index ? null : managed, index ? null : store, duplicate, ct);
        }
        if (receipt.Batch.Mode == ImportMode.Index) return;
        var primary = await db.Locations.Where(x => x.FileId == receipt.FileId && x.SourceId == null)
            .Select(x => new { x.Path, x.ObjectStoreId }).SingleAsync(ct);
        if (storage.Backup != null)
        {
            var result = await replicas.EnsureAsync(receipt.FileId!.Value, primary.Path, primary.ObjectStoreId, receipt.Hash, receipt.Bytes, ct);
            if (result != ReplicaState.Verified)
                throw new LibraryError(result == ReplicaState.Offline ? "backupOffline" : "damaged", 409);
        }
        if (receipt.Batch.Mode == ImportMode.Move && !receipt.Cleaned)
        {
            receipt.State = ReceiptState.Committed;
            if (primary.ObjectStoreId != null) throw new LibraryError("modeDenied", 403);
            await cleanup.CleanAsync(receipt, primary.Path, ct);
            receipt.Cleaned = true;
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<string> ReserveAsync(PhotoDbContext db, Receipt receipt, CancellationToken ct)
    {
        var path = receipt.Destination ?? throw new LibraryError("invalidPath");
        var stem = ArchiveLayout.Stem(path);
        var ext = ArchiveLayout.Extension(path);
        // A second batch can have been previewed before the first published. Keep the newly assigned family suffix.
        if (receipt.Kind is MediaKind.Raw or MediaKind.Xmp)
        {
            var prior = await db.Receipts.Where(r => r.BatchId == receipt.BatchId && r.FamilyKey == receipt.FamilyKey &&
                    r.FileId != null && r.Kind != receipt.Kind && r.Kind != MediaKind.Video)
                .OrderBy(r => r.Id).SelectMany(r => r.File!.Locations.Where(l => l.SourceId == null).Select(l => l.Path))
                .FirstOrDefaultAsync(ct);
            if (prior != null) stem = ArchiveLayout.Stem(prior);
        }
        var dir = StorageLayout.Resolve(storage.Library, stem[..stem.LastIndexOf('/')]);
        var names = objects.Id == null && Directory.Exists(dir)
            ? Directory.EnumerateFileSystemEntries(dir).Select(x => ArchiveLayout.Key(Path.GetFileName(x))).ToHashSet()
            : new HashSet<string>();
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var extra = attempt == 0 ? "" : "-" + receipt.Hash![..8] + (attempt > 1 ? "-" + attempt : "");
            var relative = stem + extra + "." + ext;
            if (names.Contains(ArchiveLayout.Key(Path.GetFileName(relative)))) continue;
            var key = ArchiveLayout.Key(relative);
            if (!await db.Locations.AnyAsync(l => l.SourceId == null && l.Key == key, ct)) return relative;
        }
        throw new LibraryError("conflict", 409);
    }

    private async Task CommitAsync(PhotoDbContext db, Receipt receipt, string? managed, string? store, bool duplicate, CancellationToken ct)
    {
        var relative = managed ?? receipt.Path;
        long stamp = 0;
        if (store == null)
        {
            var root = managed == null ? storage.Source(receipt.SourceId).Root : storage.Library;
            var info = new FileInfo(StorageLayout.Resolve(root, relative));
            if (!info.Exists || info.Length != receipt.Bytes) throw new LibraryError("changed", 409);
            stamp = info.LastWriteTimeUtc.Ticks;
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var file = await db.Files.Include(x => x.Locations).SingleOrDefaultAsync(x => x.Hash == receipt.Hash, ct);
        if (file == null)
        {
            file = new StoredFile
            {
                OriginalName = Path.GetFileName(receipt.Path),
                Hash = receipt.Hash!,
                Bytes = receipt.Bytes,
                Kind = receipt.Kind!.Value,
                Facts = receipt.Facts,
                Issue = receipt.Facts.Issue
            };
            db.Files.Add(file);
        }
        var sourceId = managed == null ? receipt.SourceId : null;
        var location = file.Locations.FirstOrDefault(x => x.SourceId == sourceId && x.Path == relative);
        if (location == null)
        {
            db.Locations.Add(new FileLocation
            {
                File = file,
                Path = relative,
                SourceId = sourceId,
                ObjectStoreId = store,
                Key = ArchiveLayout.Key(relative),
                Modified = stamp
            });
            if (managed != null && storage.Backup != null) file.Replica = ReplicaState.Pending;
        }
        else location.Modified = stamp;

        WorkItem? analysis = null;
        if (file.Kind != MediaKind.Xmp && file.AnalysisRevision != PreviewRenderer.Revision &&
            (file.Id == 0 || !await db.Jobs.AnyAsync(j => j.FileId == file.Id && j.Kind == WorkKind.Analyze
                && (j.State == JobState.Running || j.State == JobState.Waiting), ct)))
        {
            analysis = new WorkItem { Kind = WorkKind.Analyze, File = file, Revision = PreviewRenderer.Revision };
            db.Jobs.Add(analysis);
        }
        receipt.File = file;
        receipt.Duplicate = duplicate;
        await CaptureLinker.LinkAsync(db, receipt, file, ct);
        receipt.State = ReceiptState.Committed;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (analysis != null) queue.Signal(analysis.Id, analysis.Kind);
    }
}
