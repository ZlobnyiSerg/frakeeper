using Frakeeper.Application;
using Frakeeper.Application.Sources;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Media;
using Frakeeper.Infrastructure.Storage;

namespace Frakeeper.Infrastructure.Sources;

internal sealed record ManagedLocation(string Path, string? ObjectStoreId);

internal interface IContentIndex
{
    Task<IReadOnlyDictionary<string, ManagedLocation?>> FindAsync(string[] hashes, CancellationToken ct);
    Task<HashSet<string>> ReservedAsync(IEnumerable<string> keys, CancellationToken ct);
}

internal sealed class SourceBrowser(StorageLayout storage, IMediaReader media, IContentIndex index, IObjectStore objects,
    TimeProvider clock) : ISourceBrowser
{
    private const int MaxEntries = 25000;

    public FolderResponse Browse(string id, string relative)
    {
        var root = storage.Source(id).Root;
        var path = StorageLayout.Resolve(root, relative);
        if (!Directory.Exists(path)) throw new LibraryError("offline", 409);
        var folders = new DirectoryInfo(path).EnumerateDirectories()
            .Where(x => !x.Attributes.HasFlag(FileAttributes.ReparsePoint) && !x.Name.StartsWith('.'))
            .Select(x => x.Name).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return new FolderResponse(relative, folders);
    }

    public Task<ImportPlan> PreviewAsync(Intake intake, CancellationToken ct) => ScanAsync(intake, null, ct);

    internal async Task<ImportPlan> ScanAsync(Intake intake, Func<string, FileInfo, bool>? eligible, CancellationToken ct)
    {
        var source = storage.Source(intake.SourceId);
        if (!Enum.IsDefined(intake.Mode) || (intake.Mode == ImportMode.Move && !source.AllowMove))
            throw new LibraryError("modeDenied", 403);
        if (!Directory.Exists(StorageLayout.Resolve(source.Root, intake.Path))) throw new LibraryError("offline", 409);
        var files = new List<Candidate>();
        var paths = new Stack<string>();
        paths.Push(intake.Path);

        // A non-recursive walk gives each subdirectory its own access check and failure status.
        while (paths.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var parent = StorageLayout.Resolve(source.Root, folder);
                foreach (var file in new DirectoryInfo(parent).EnumerateFileSystemInfos().OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    ct.ThrowIfCancellationRequested();
                    if (files.Count + paths.Count >= MaxEntries) throw new LibraryError("tooManyFiles", 413);
                    var path = StorageLayout.Append(folder, file.Name);
                    if (file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        files.Add(new Candidate(path, null, 0, 0, null, new(), "linked"));
                        continue;
                    }
                    if (file is DirectoryInfo)
                    {
                        if (!file.Name.StartsWith('.')) paths.Push(path);
                        continue;
                    }
                    if (eligible == null || eligible(path, (FileInfo)file))
                        files.Add(await InspectAsync(source, path, (FileInfo)file, ct));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                files.Add(new Candidate(folder, null, 0, 0, null, new(), "inaccessible"));
            }
        }
        var result = await ArrangeAsync(files, intake.Mode, ct);
        return new ImportPlan(intake, result);
    }

    private async Task<Candidate> InspectAsync(SourceRoot source, string path, FileInfo file, CancellationToken ct)
    {
        var kind = ArchiveLayout.Identify(file.Name);
        var candidate = new Candidate(path, kind, file.Length, file.LastWriteTimeUtc.Ticks, null, new());
        if (file.Name.StartsWith('.') || file.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
            || file.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            return candidate with { Reason = "temporary" };
        if (kind == null) return candidate with { Reason = "unsupported" };
        // Sony stores video posters alongside the clip tree. They are not separate exposures.
        if (kind == MediaKind.Jpeg && ("/" + path).EndsWith("/M4ROOT/THMBNL/" + file.Name, StringComparison.OrdinalIgnoreCase))
            return candidate with { Reason = "cameraThumbnail" };
        if (file.Length == 0) return candidate with { Reason = "empty" };
        if (clock.GetUtcNow().UtcDateTime - file.LastWriteTimeUtc < TimeSpan.FromSeconds(storage.Options.StableSeconds))
            return candidate with { Reason = "unstable" };
        try
        {
            var absolute = StorageLayout.Resolve(source.Root, path);
            await using var stream = FileIntegrity.Open(absolute);
            var facts = await media.ReadAsync(absolute, kind.Value, stream, ct);
            stream.Position = 0;
            var hash = await FileIntegrity.HashAsync(stream, ct);
            if (!FileIntegrity.SameStamp(absolute, candidate.Bytes, candidate.Modified))
                return candidate with { Reason = "unstable" };
            return candidate with { Facts = facts, Hash = hash };
        }
        catch (LibraryError ex) { return candidate with { Reason = ex.Code }; }
        catch (UnauthorizedAccessException) { return candidate with { Reason = "inaccessible" }; }
        catch (IOException) { return candidate with { Reason = "unstable" }; }
    }

    private async Task<IReadOnlyList<PlanEntry>> ArrangeAsync(List<Candidate> files, ImportMode mode, CancellationToken ct)
    {
        var known = await index.FindAsync(files.Where(x => x.Hash != null).Select(x => x.Hash!).Distinct().ToArray(), ct);
        var processed = new Dictionary<string, string?>();
        var families = files.GroupBy(x => Path.GetDirectoryName(x.Path) + "/" +
            ArchiveLayout.Key(ArchiveLayout.Family(Path.GetFileName(x.Path))), StringComparer.Ordinal).ToArray();
        // S3 keys are content hashes. Reserve logical names from SQLite in batches, without listing the bucket.
        var reserved = objects.Id == null || mode == ImportMode.Index ? new HashSet<string>() :
            await index.ReservedAsync(families.SelectMany(family =>
            {
                var day = family.FirstOrDefault(x => x.Kind is MediaKind.Jpeg or MediaKind.Raw or MediaKind.Heif
                    && x.Facts.Captured != null)?.Facts.Captured;
                return family.Where(x => x.Hash != null).Select(x => ArchiveLayout.Key(
                    ArchiveLayout.Base(Path.GetFileName(x.Path), x.Facts.Captured ?? day) + "." + ArchiveLayout.Extension(x.Path)));
            }), ct);
        var folders = new Dictionary<string, HashSet<string>>();
        var entries = new List<PlanEntry>(files.Count);
        foreach (var family in families)
        {
            var mediaFiles = family.Where(f => f.Hash != null && f.Kind is MediaKind.Jpeg or MediaKind.Heif or MediaKind.Raw).ToList();
            var uniquePair = mediaFiles.Count > 0 && mediaFiles.GroupBy(f => f.Kind).All(g => g.Count() == 1) &&
                mediaFiles.All(f => MediaFacts.Compatible(f.Facts, mediaFiles[0].Facts));
            var companion = uniquePair ? mediaFiles.Find(f => f.Facts.Captured != null) : null;
            string? baseName = null;
            foreach (var original in family.OrderBy(f => f.Kind == MediaKind.Xmp ? 2 : f.Kind == MediaKind.Raw ? 1 : 0))
            {
                ct.ThrowIfCancellationRequested();
                if (original.Hash is not { } hash)
                {
                    entries.Add(new(original, PlanAction.Skip, null));
                    continue;
                }
                var item = original;
                var paired = uniquePair && item.Kind is not MediaKind.Video;
                if (paired && item.Facts.Captured == null && companion != null)
                    item = item with
                    {
                        Facts = item.Facts with
                        {
                            Captured = companion.Facts.Captured,
                            Offset = companion.Facts.Offset,
                            DateSource = "Companion"
                        }
                    };

                if (!processed.ContainsKey(hash) && known.TryGetValue(hash, out var location) &&
                    (mode == ImportMode.Index || location != null && (location.ObjectStoreId is { } store
                        ? await objects.MatchesAsync(store, hash, item.Bytes, ct)
                        : await FileIntegrity.MatchesAsync(StorageLayout.Resolve(storage.Library, location.Path), hash, item.Bytes, ct))))
                    processed[hash] = location?.Path;
                if (processed.TryGetValue(hash, out var existing))
                {
                    entries.Add(new(item, PlanAction.Duplicate, mode == ImportMode.Index ? null : existing));
                    if (paired && existing != null) baseName = ArchiveLayout.Stem(existing);
                    continue;
                }
                if (mode == ImportMode.Index)
                {
                    entries.Add(new(item, PlanAction.New, null));
                    processed.Add(hash, null);
                    continue;
                }
                var name = Path.GetFileName(item.Path);
                var preferred = ArchiveLayout.Base(name, item.Facts.Captured);
                var target = paired && baseName != null ? baseName : preferred;
                var suffixes = paired && baseName == null
                    ? family.Where(f => f.Hash != null && f.Kind != MediaKind.Video).Select(f => ArchiveLayout.Extension(f.Path)).ToArray()
                    : [ArchiveLayout.Extension(name)];
                var attempt = 0;
                while (suffixes.Any(ext => Occupied(target + "." + ext)))
                {
                    target = preferred + "-" + hash[..8] + (attempt == 0 ? "" : "-" + attempt);
                    attempt++;
                }
                if (paired) baseName = target;
                var destination = target + "." + ArchiveLayout.Extension(name);
                reserved.Add(ArchiveLayout.Key(destination));
                entries.Add(new(item, target == preferred ? PlanAction.New : PlanAction.Rename, destination));
                processed.Add(hash, destination);
            }
        }
        return entries;

        bool Occupied(string relative)
        {
            if (reserved.Contains(ArchiveLayout.Key(relative))) return true;
            if (objects.Id != null) return false;
            var parent = relative[..relative.LastIndexOf('/')];
            if (!folders.TryGetValue(parent, out var names))
            {
                var full = StorageLayout.Resolve(storage.Library, parent);
                names = Directory.Exists(full)
                    ? Directory.EnumerateFileSystemEntries(full).Select(f => ArchiveLayout.Key(Path.GetFileName(f))).ToHashSet()
                    : [];
                folders[parent] = names;
            }
            return names.Contains(ArchiveLayout.Key(Path.GetFileName(relative)));
        }
    }
}
