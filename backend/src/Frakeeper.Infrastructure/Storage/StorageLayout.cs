using System.Text.RegularExpressions;
using Frakeeper.Application;

namespace Frakeeper.Infrastructure.Storage;

public sealed class LibraryOptions
{
    public string? Home { get; set; }
    public string? State { get; set; }
    public string? Cache { get; set; }
    public string? Library { get; set; }
    public string? Backup { get; set; }
    public S3Options? S3 { get; set; }
    public SourceOptions[] Sources { get; set; } = [];
    public int StableSeconds { get; set; } = 5;
    public bool UseFileSystemWatcher { get; set; } = true;
    public int RescanSeconds { get; set; } = 60;
    public int CacheMiB { get; set; } = 2048;
    public string ExifTool { get; set; } = "exiftool";
    public string Ffprobe { get; set; } = "ffprobe";
    public string Ffmpeg { get; set; } = "ffmpeg";
}

public sealed class SourceOptions
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public bool AllowMove { get; set; }
    public bool WatchOnFirstRun { get; set; }
}

public sealed record SourceRoot(string Id, string Name, string Root, bool AllowMove);

/// <summary>Root IDs, never client-supplied absolute paths, select filesystem access.</summary>
public sealed class StorageLayout
{
    public string State { get; }
    public string Cache { get; }
    public string Library { get; }
    public string? Backup { get; }
    public IReadOnlyList<SourceRoot> Sources { get; }
    public LibraryOptions Options { get; }
    public string Database => Path.Combine(State, "catalogue.sqlite");

    public StorageLayout(LibraryOptions options)
    {
        Options = options;
        var home = Absolute(options.Home ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Frakeeper"));
        State = Absolute(options.State ?? Path.Combine(home, "state"));
        Cache = Absolute(options.Cache ?? Path.Combine(home, "cache"));
        Library = Absolute(options.Library ?? Path.Combine(home, "library"));
        Backup = string.IsNullOrWhiteSpace(options.Backup) ? null : Absolute(options.Backup);
        var defaults = options.Sources.Length == 0;
        var sources = defaults
            ? [new SourceOptions { Id = "inbox", Name = "Incoming", Path = Path.Combine(home, "Incoming") }]
            : options.Sources;
        Sources = sources.Select(x => new SourceRoot(x.Id, string.IsNullOrWhiteSpace(x.Name) ? x.Id : x.Name,
            Absolute(x.Path), x.AllowMove && options.S3 == null)).ToArray();
        if (Sources.Any(x => !Regex.IsMatch(x.Id, @"\A[A-Za-z0-9_-]{1,48}\z") || x.Name.Length > 120)
            || Sources.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Sources.Count)
            throw new InvalidOperationException("Set unique source IDs and short names in Frakeeper:Sources.");

        var paths = Sources.Select(x => x.Root).Concat([State, Cache, Library])
            .Concat(Backup is null ? [] : new[] { Backup }).ToArray();
        foreach (var path in paths)
        {
            if (File.Exists(path) || Path.GetPathRoot(path) == path ||
                paths.Count(other => Within(other, path) || Within(path, other)) != 1)
                throw new InvalidOperationException("Configure separate directories for all storage roots.");
            // Walking from the filesystem root detects a junction even in a parent folder.
            EnsureAbsolutePath(path);
        }
        if (options.StableSeconds is < 1 or > 3600 || options.RescanSeconds is < 2 or > 86400 ||
            options.CacheMiB is < 16 or > 1048576)
            throw new InvalidOperationException("Invalid stability, scan or cache limit.");

        CreatePrivate(State);
        CreatePrivate(Cache);
        // Never create a missing card, a mounted backup, or the archive on preview.
        if (defaults) CreatePrivate(Sources[0].Root);
    }

    public SourceRoot Source(string id) =>
        Sources.FirstOrDefault(x => x.Id == id) ?? throw new LibraryError("sourceMissing", 404);

    public void ProtectWebRoot(string path)
    {
        var web = Absolute(path);
        if (Sources.Select(s => s.Root).Concat([State, Cache, Library, Backup]).OfType<string>()
            .Any(dir => Within(dir, web) || Within(web, dir)))
            throw new InvalidOperationException("Keep all media, credentials and state outside the web root.");
    }

    public static void CreatePrivate(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static string Absolute(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidOperationException("Storage directories must use absolute paths.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool Within(string path, string root) =>
        string.Equals(path, root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public static void CheckEntry(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new LibraryError("linked");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private static void EnsureAbsolutePath(string path)
    {
        for (string? current = path; current != null; current = Path.GetDirectoryName(current))
            CheckEntry(current);
    }

    public static bool Online(string root)
    {
        try
        {
            EnsureAbsolutePath(root);
            if (!Directory.Exists(root)) return false;
            using var entries = Directory.EnumerateFileSystemEntries(root).GetEnumerator();
            entries.MoveNext();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LibraryError) { return false; }
    }

    public static string Resolve(string root, string relative)
    {
        EnsureAbsolutePath(root);
        if (relative.Length == 0) return root;
        if (relative.Length > 4096 || relative.Contains('\\') || relative.Contains(':') ||
            relative.Any(char.IsControl) || Path.IsPathRooted(relative))
            throw new LibraryError("invalidPath");
        var path = root;
        foreach (var part in relative.Split('/'))
        {
            if (part is "" or "." or ".." || (OperatingSystem.IsWindows() &&
                (part.EndsWith(' ') || part.EndsWith('.') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)))
                throw new LibraryError("invalidPath");
            path = Path.Join(path, part);
            CheckEntry(path);
        }
        if (!Within(Path.GetFullPath(path), root)) throw new LibraryError("invalidPath");
        return path;
    }

    public static string Append(string folder, string name) =>
        folder.Length == 0 ? name : folder + "/" + name;
}
