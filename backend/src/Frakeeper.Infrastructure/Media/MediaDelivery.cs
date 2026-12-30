using Frakeeper.Application;
using Frakeeper.Application.Review;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Jobs;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Media;

internal sealed class FileAccessService(StorageLayout storage)
{
    internal async Task<string?> LocateAsync(StoredFile file, CancellationToken ct)
    {
        foreach (var location in file.Locations.OrderBy(x => x.SourceId == null ? 0 : 1))
        {
            try
            {
                var root = location.SourceId == null ? storage.Library : storage.Source(location.SourceId).Root;
                var path = StorageLayout.Resolve(root, location.Path);
                // Restored replicas may have a different modification time. Recheck the bytes before accepting them.
                if (FileIntegrity.SameStamp(path, file.Bytes, location.Modified) ||
                    await FileIntegrity.MatchesAsync(path, file.Hash, file.Bytes, ct)) return path;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or LibraryError) { }
        }
        return null;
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
        var original = await files.LocateAsync(file, ct) ?? throw new LibraryError("offline", 409);
        var stream = FileIntegrity.Open(original);
        try
        {
            if (stream.Length != file.Bytes || await FileIntegrity.HashAsync(stream, ct) != file.Hash)
                throw new LibraryError("changed", 409);
            stream.Position = 0;
            return file.Kind switch
            {
                MediaKind.Video => new(stream, "video/mp4"),
                MediaKind.Jpeg => new(stream, "image/jpeg"),
                _ => new(stream, "application/octet-stream", file.OriginalName)
            };
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }
}
