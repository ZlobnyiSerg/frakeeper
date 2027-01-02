using Frakeeper.Application;
using Frakeeper.Application.Review;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Jobs;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Media;

internal sealed class FileAccessService(StorageLayout storage, IObjectStore objects)
{
    internal async Task<FileLocation?> LocateAsync(StoredFile file, CancellationToken ct)
    {
        // Only the detail view of a managed copy may use the fast path. Removable
        // sources can have identical file names, lengths and timestamps on different cards.
        var managed = file.Locations.FirstOrDefault(l => l.SourceId == null);
        if (managed != null)
        {
            try
            {
                if (managed.ObjectStoreId is { } store)
                    return await objects.ExistsAsync(store, file.Hash, file.Bytes, ct) ? managed : null;
                var path = StorageLayout.Resolve(storage.Library, managed.Path);
                if (FileIntegrity.SameStamp(path, file.Bytes, managed.Modified)) return managed;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or LibraryError) { }
        }
        try
        {
            var (location, stream) = await OpenVerifiedAsync(file, ct);
            await stream.DisposeAsync();
            return location;
        }
        catch (LibraryError) { return null; }
    }

    internal async Task<(FileLocation Location, FileStream Stream)> OpenVerifiedAsync(StoredFile file, CancellationToken ct)
    {
        var changed = false;
        LibraryError? remoteError = null;
        foreach (var location in file.Locations.OrderBy(l => l.SourceId != null).ThenBy(l => l.Id))
        {
            ct.ThrowIfCancellationRequested();
            FileStream? stream = null;
            try
            {
                if (location.ObjectStoreId is { } store)
                {
                    try { return (location, await objects.OpenAsync(store, file.Hash, file.Bytes, ct)); }
                    catch (LibraryError ex) { remoteError = ex; continue; }
                }
                var root = location.SourceId == null ? storage.Library : storage.Source(location.SourceId).Root;
                stream = FileIntegrity.Open(StorageLayout.Resolve(root, location.Path));
                if (stream.Length != file.Bytes || await FileIntegrity.HashAsync(stream, ct) != file.Hash)
                {
                    changed = true;
                    continue;
                }
                stream.Position = 0;
                var verified = stream;
                stream = null; // The caller owns the same handle that was hashed.
                return (location, verified);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or LibraryError) { }
            finally
            {
                if (stream != null) await stream.DisposeAsync();
            }
        }
        throw remoteError ?? new LibraryError(changed ? "changed" : "offline", 409);
    }

    internal string PreviewPath(StoredFile file)
    {
        if (file.Hash.Length != 64 || !file.Hash.All(char.IsAsciiHexDigit)) throw new LibraryError("invalidMedia");
        return StorageLayout.Resolve(storage.Cache, $"previews/{file.Hash}-v{PreviewRenderer.Revision}.jpg");
    }

    internal void TrimCache(string keep)
    {
        var folder = new DirectoryInfo(StorageLayout.Resolve(storage.Cache, "previews"));
        var items = folder.EnumerateFiles("*-v*.jpg").Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .OrderBy(f => f.LastWriteTimeUtc).ToArray();
        long bytes = items.Sum(f => f.Length);
        foreach (var file in items)
        {
            if (bytes <= storage.Options.CacheMiB * 1024L * 1024) break;
            if (file.FullName == keep || file.Name.Length < 70 || !file.Name[..64].All(char.IsAsciiHexDigit)) continue;
            try
            {
                var size = file.Length;
                file.Delete();
                bytes -= size;
            }
            catch (IOException) { }
        }
    }
}

internal sealed class MediaDelivery(IDbContextFactory<PhotoDbContext> factory, FileAccessService files,
    AnalysisQueue analysis) : IMediaDelivery
{
    public async Task<MediaContent> OpenAsync(long id, bool preview, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var file = await db.Files.Where(f => db.Assets.Any(a => a.Id == id && a.FileId == f.Id))
            .AsNoTracking().Include(x => x.Locations).SingleOrDefaultAsync(ct) ?? throw new LibraryError("missing", 404);
        if (preview)
        {
            if (file.Kind == MediaKind.Xmp) throw new LibraryError("previewUnavailable", 404);
            var path = files.PreviewPath(file);
            if (!File.Exists(path))
            {
                if (!file.HasPreview && file.AnalysisRevision == PreviewRenderer.Revision)
                    throw new LibraryError("previewUnavailable", 404);
                await analysis.EnqueueAsync([file.Id], ct);
                for (int attempt = 0; attempt < 120 && !File.Exists(path); attempt++) await Task.Delay(100, ct);
                if (!File.Exists(path)) throw new LibraryError("previewUnavailable", 404);
            }
            return new(FileIntegrity.Open(path), "image/jpeg");
        }
        var (_, stream) = await files.OpenVerifiedAsync(file, ct);
        return file.Kind switch
        {
            MediaKind.Video => new(stream, "video/mp4"),
            MediaKind.Jpeg => new(stream, "image/jpeg"),
            _ => new(stream, "application/octet-stream", file.OriginalName)
        };
    }
}
