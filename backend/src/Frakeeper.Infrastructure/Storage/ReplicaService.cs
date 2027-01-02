using Frakeeper.Application;
using Frakeeper.Application.Import;
using Frakeeper.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Storage;

internal interface IReplicaService
{
    Task<ReplicaState> EnsureAsync(long id, string relative, string? store, string hash, long bytes, CancellationToken ct);
}

internal sealed class ReplicaService(StorageLayout storage, IVerifiedWriter writer, IObjectStore objects, IDbContextFactory<PhotoDbContext> factory,
    TimeProvider clock) : IReplicaService
{
    public async Task<ReplicaState> EnsureAsync(long id, string relative, string? store, string hash, long bytes, CancellationToken ct)
    {
        if (storage.Backup == null) return ReplicaState.None;
        var result = ReplicaState.Offline;
        try
        {
            var backup = storage.Backup;
            if (StorageLayout.Online(backup))
            {
                var target = StorageLayout.Resolve(backup, relative);
                if (!File.Exists(target))
                {
                    await using var remote = store == null ? null : await objects.OpenAsync(store, hash, bytes, ct);
                    var original = remote?.Name ?? StorageLayout.Resolve(storage.Library, relative);
                    if (remote != null || await FileIntegrity.MatchesAsync(original, hash, bytes, ct))
                        await writer.CopyAsync(original, backup, relative, Guid.NewGuid(), hash, bytes, ct);
                }
                result = !File.Exists(target) ? ReplicaState.Missing :
                    await FileIntegrity.MatchesAsync(target, hash, bytes, ct) ? ReplicaState.Verified : ReplicaState.Damaged;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LibraryError)
        {
            result = ReplicaState.Offline;
        }
        await using var db = await factory.CreateDbContextAsync(ct);
        long? verified = result == ReplicaState.Verified ? clock.GetUtcNow().ToUnixTimeMilliseconds() : null;
        await db.Files.Where(f => f.Id == id).ExecuteUpdateAsync(setters => setters
            .SetProperty(f => f.Replica, result).SetProperty(f => f.VerifiedAt, verified), ct);
        return result;
    }
}
