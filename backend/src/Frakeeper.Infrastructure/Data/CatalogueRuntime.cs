using Frakeeper.Application;
using Frakeeper.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Frakeeper.Infrastructure.Data;

public interface ICatalogueRuntime
{
    bool Ready { get; }
    Task InitializeAsync(CancellationToken ct);
}

internal sealed class CatalogueRuntime(StorageLayout storage, IDbContextFactory<PhotoDbContext> factory,
    ILogger<CatalogueRuntime> logger) : ICatalogueRuntime, IDisposable
{
    private FileStream? owner;
    public bool Ready { get; private set; }

    public async Task InitializeAsync(CancellationToken ct)
    {
        try
        {
            owner = new FileStream(StorageLayout.Resolve(storage.State, "catalogue.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            StorageLayout.CheckEntry(storage.Database);
            await using var db = await factory.CreateDbContextAsync(ct);
            var installed = (await db.Database.GetAppliedMigrationsAsync(ct)).ToArray();
            if (!installed.SequenceEqual(db.Database.GetMigrations().Take(installed.Length)))
                throw new LibraryError("unknownSchema");
            if (installed.Length != db.Database.GetMigrations().Count())
            {
                if (installed.Length > 0) await Maintenance.BackupBeforeUpgradeAsync(storage, ct);
                await db.Database.MigrateAsync(ct);
            }
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
            if (installed.Length == 0)
            {
                foreach (var source in storage.Options.Sources.Where(s => s.WatchOnFirstRun))
                    db.Watches.Add(new WatchPolicy { SourceId = source.Id, Enabled = true, Mode = Domain.Layout.ImportMode.Copy });
                await db.SaveChangesAsync(ct);
            }
            if (!await db.Settings.AsNoTracking().AnyAsync(x => x.Id == 1, ct))
                throw new LibraryError("invalidSchema");
            // We hold the process lock. No earlier owner can still be writing this library.
            await db.Jobs.Where(x => x.State == JobState.Running).ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.State, JobState.Waiting).SetProperty(x => x.LeaseUntil, 0L)
                .SetProperty(x => x.LeaseOwner, Guid.Empty), ct);
            Ready = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("Catalogue unavailable ({Type}). Background jobs disabled. Check schema, disk and single ownership.",
                ex.GetType().Name);
        }
    }

    public void Dispose() => owner?.Dispose();
}
