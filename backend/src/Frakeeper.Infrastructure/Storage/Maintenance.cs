using Frakeeper.Application;
using Frakeeper.Application.Import;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Jobs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Storage;

internal sealed class Maintenance(IDbContextFactory<PhotoDbContext> factory, IReplicaService replicas, StorageLayout storage,
    JobQueue jobs, TimeProvider clock) : IMaintenance, IJobHandler
{
    public bool Supports(WorkKind kind) => kind is WorkKind.Verify or WorkKind.Snapshot;

    public async Task ScheduleAsync(bool snapshot, CancellationToken ct)
    {
        if (!snapshot && storage.Backup == null) throw new LibraryError("backupMissing", 409);
        if (storage.Backup != null && !StorageLayout.Online(storage.Backup))
            throw new LibraryError("backupOffline", 409);
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var kind = snapshot ? WorkKind.Snapshot : WorkKind.Verify;
        if (await db.Jobs.AnyAsync(j => j.Kind == kind && (j.State == JobState.Waiting || j.State == JobState.Running), ct))
            return;
        var job = new WorkItem { Kind = kind };
        db.Jobs.Add(job);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        jobs.Signal(job.Id, job.Kind);
    }

    public async Task RunAsync(WorkItem job, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var state = await db.Settings.SingleAsync(ct);
        try
        {
            state.BackupIssue = null;
            if (job.Kind == WorkKind.Snapshot)
            {
                var destination = storage.Backup ?? storage.State;
                if (!StorageLayout.Online(destination)) throw new LibraryError("backupOffline", 409);
                var dir = StorageLayout.Resolve(destination, "snapshots");
                StorageLayout.CreatePrivate(dir);
                var now = clock.GetUtcNow();
                var stem = $"catalogue-{now:yyyyMMdd-HHmmssfff}-{job.Id}";
                var temp = StorageLayout.Resolve(dir, stem + ".partial");
                var final = StorageLayout.Resolve(dir, stem + ".sqlite");
                await SaveSnapshotAsync(storage.Database, temp, final, true, ct);
                state.SnapshotAt = now.ToUnixTimeMilliseconds();
            }
            else
            {
                long after = 0;
                for (; ; )
                {
                    var items = await db.Locations.Where(l => l.SourceId == null && l.Id > after)
                        .OrderBy(l => l.Id).Select(l => new { l.Id, l.FileId, l.Path, l.ObjectStoreId, l.File.Hash, l.File.Bytes })
                        .Take(100).ToListAsync(ct);
                    if (items.Count == 0) break;
                    foreach (var item in items)
                    {
                        var status = await replicas.EnsureAsync(item.FileId, item.Path, item.ObjectStoreId, item.Hash, item.Bytes, ct);
                        if (status != ReplicaState.Verified)
                            state.BackupIssue = status == ReplicaState.Offline ? "backupOffline" : "damaged";
                    }
                    after = items[^1].Id;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            state.BackupIssue = ex is LibraryError error ? error.Code : "storageError";
            await db.SaveChangesAsync(ct);
            throw;
        }
        await db.SaveChangesAsync(ct);
    }

    internal static async Task BackupBeforeUpgradeAsync(StorageLayout storage, CancellationToken ct)
    {
        var snapshots = StorageLayout.Resolve(storage.State, "before-upgrade");
        StorageLayout.CreatePrivate(snapshots);
        var path = StorageLayout.Resolve(snapshots, $"catalogue-{Guid.NewGuid():N}.sqlite");
        await SaveSnapshotAsync(storage.Database, path + ".partial", path, false, ct);
    }

    private static async Task SaveSnapshotAsync(string database, string temp, string final, bool manual, CancellationToken ct)
    {
        var sourceConnection = new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Pooling = false,
            Mode = SqliteOpenMode.ReadOnly
        };
        var destination = new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false };
        if (File.Exists(temp) || File.Exists(final)) throw new LibraryError("conflict", 409);
        await using (var source = new SqliteConnection(sourceConnection.ToString()))
        await using (var target = new SqliteConnection(destination.ToString()))
        {
            await source.OpenAsync(ct);
            await target.OpenAsync(ct);
            await CopyLiveDatabaseAsync(source, target, ct);
            await using var cmd = target.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=DELETE;";
            await cmd.ExecuteNonQueryAsync(ct);
            if (manual)
            {
                // Snapshotting can capture the snapshot job itself. Do not schedule it again during restore.
                cmd.CommandText = "UPDATE Jobs SET State=$done WHERE Kind=$kind AND State=$running;";
                cmd.Parameters.AddWithValue("$done", (int)JobState.Done);
                cmd.Parameters.AddWithValue("$kind", (int)WorkKind.Snapshot);
                cmd.Parameters.AddWithValue("$running", (int)JobState.Running);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            cmd.CommandText = "PRAGMA integrity_check;";
            if ((string?)await cmd.ExecuteScalarAsync(ct) != "ok") throw new LibraryError("damaged", 409);
        }
        ct.ThrowIfCancellationRequested();
        File.Move(temp, final, overwrite: false);
    }

    private static async Task CopyLiveDatabaseAsync(SqliteConnection source, SqliteConnection target, CancellationToken ct)
    {
        // BackupDatabase can return BUSY directly when another connection is reopening the WAL.
        // Match the primary code so extended results such as SQLITE_BUSY_RECOVERY also retry.
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                source.BackupDatabase(target);
                return;
            }
            catch (SqliteException e) when ((e.SqliteErrorCode & 0xff) is 5 or 6)
            {
                if (attempt == 7) throw new LibraryError("storageError", 503);
                await Task.Delay(TimeSpan.FromMilliseconds(20 << attempt), ct);
            }
        }
    }
}
