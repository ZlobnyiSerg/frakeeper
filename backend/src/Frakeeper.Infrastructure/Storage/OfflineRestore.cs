using Frakeeper.Application;
using Frakeeper.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Storage;

/// <summary>Offline recovery for a trusted snapshot. Never writes to a running catalogue or to the replica.</summary>
public static class OfflineRestore
{
    public static async Task<int> RestoreAsync(string snapshot, string from, string target, string? only,
        CancellationToken ct)
    {
        if (!new[] { snapshot, from, target }.All(Path.IsPathFullyQualified) ||
            !File.Exists(snapshot) || !Directory.Exists(from) || File.Exists(target) || Directory.Exists(target))
            throw new LibraryError("restorePaths");

        var layout = new StorageLayout(new LibraryOptions { Home = target, Backup = from });
        var staging = StorageLayout.Resolve(layout.State, "restore.partial");
        StorageLayout.CheckEntry(snapshot);
        var input = new SqliteConnectionStringBuilder { DataSource = snapshot, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        var output = new SqliteConnectionStringBuilder { DataSource = staging, Pooling = false };
        if (File.Exists(staging)) throw new LibraryError("conflict");
        await using (var original = new SqliteConnection(input.ToString()))
        await using (var restored = new SqliteConnection(output.ToString()))
        {
            await original.OpenAsync(ct);
            await restored.OpenAsync(ct);
            original.BackupDatabase(restored);
            await using var check = restored.CreateCommand();
            check.CommandText = "PRAGMA integrity_check;";
            if ((string?)await check.ExecuteScalarAsync(ct) != "ok") throw new LibraryError("damaged");
            check.CommandText = "PRAGMA foreign_key_check;";
            if (await check.ExecuteScalarAsync(ct) != null) throw new LibraryError("damaged");
        }

        int count = 0;
        var writer = new VerifiedWriter();
        var options = new DbContextOptionsBuilder<PhotoDbContext>().UseSqlite(output.ToString()).Options;
        await using (var db = new PhotoDbContext(options))
        {
            var known = db.Database.GetMigrations().ToArray();
            var installed = (await db.Database.GetAppliedMigrationsAsync(ct)).ToArray();
            if (installed.Length == 0 || !installed.SequenceEqual(known.Take(installed.Length)))
                throw new LibraryError("unknownSchema");
            if (known.Length > installed.Length) await db.Database.MigrateAsync(ct);
            // Do not run any source policy on a newly mounted volume until the owner opts in again.
            await db.Watches.ExecuteUpdateAsync(update => update.SetProperty(w => w.Enabled, false), ct);
            // An old snapshot must not re-enable a link the owner has since revoked.
            await db.Albums.ExecuteUpdateAsync(update => update.SetProperty(a => a.ShareId, (Guid?)null)
                .SetProperty(a => a.SharePasswordHash, (string?)null).SetProperty(a => a.ShareVideos, false), ct);
            await db.Jobs.Where(j => j.State == JobState.Running || j.State == JobState.Waiting)
                .ExecuteUpdateAsync(update => update.SetProperty(j => j.State, JobState.Failed)
                    .SetProperty(j => j.Issue, "restorePaused").SetProperty(j => j.LeaseOwner, Guid.Empty), ct);
            await db.Receipts.Where(r => r.State == ReceiptState.Waiting || r.State == ReceiptState.Committed)
                .ExecuteUpdateAsync(update => update.SetProperty(r => r.State, ReceiptState.Failed)
                    .SetProperty(r => r.Issue, "restorePaused"), ct);
            await db.Batches.Where(b => b.State == Application.Import.BatchState.Queued ||
                    b.State == Application.Import.BatchState.Running)
                .ExecuteUpdateAsync(update => update.SetProperty(b => b.State, Application.Import.BatchState.Failed)
                    .SetProperty(b => b.Failed, b => b.Failed + b.Total - b.Done)
                    .SetProperty(b => b.Done, b => b.Total).SetProperty(b => b.Version, b => b.Version + 1), ct);

            long cursor = 0;
            while (true)
            {
                var chunk = await db.Locations.Where(l => l.SourceId == null && l.Id > cursor &&
                        (only == null || l.Path == only))
                    .OrderBy(l => l.Id).Select(l => new { l.Id, l.File.Hash, l.File.Bytes, l.Path }).Take(100).ToListAsync(ct);
                if (chunk.Count == 0) break;
                foreach (var row in chunk)
                {
                    if (!row.Path.StartsWith("Originals/", StringComparison.Ordinal)) throw new LibraryError("invalidPath");
                    var source = StorageLayout.Resolve(layout.Backup!, row.Path);
                    await writer.CopyAsync(source, layout.Library, row.Path, Guid.NewGuid(), row.Hash, row.Bytes, ct);
                    var path = StorageLayout.Resolve(layout.Library, row.Path);
                    var stamp = File.GetLastWriteTimeUtc(path).Ticks;
                    await db.Locations.Where(l => l.Id == row.Id)
                        .ExecuteUpdateAsync(update => update.SetProperty(l => l.Modified, stamp)
                            .SetProperty(l => l.ObjectStoreId, (string?)null), ct);
                    count++;
                }
                cursor = chunk[^1].Id;
            }
            if (only != null && count != 1) throw new LibraryError("missing");
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;", ct);
        }
        ct.ThrowIfCancellationRequested();
        File.Move(staging, layout.Database, overwrite: false);
        return count;
    }
}
