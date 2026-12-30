using System.Security.Cryptography;
using Frakeeper.Application;

namespace Frakeeper.Infrastructure.Storage;

internal static class FileIntegrity
{
    public static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
        128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

    public static async Task<string> HashAsync(Stream input, CancellationToken ct) =>
        Convert.ToHexStringLower(await SHA256.HashDataAsync(input, ct));

    public static bool SameStamp(string path, long length, long modified)
    {
        var info = new FileInfo(path);
        return info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint)
            && info.Length == length && info.LastWriteTimeUtc.Ticks == modified;
    }

    public static async Task<bool> MatchesAsync(string path, string expected, long length, CancellationToken ct)
    {
        if (!File.Exists(path)) return false;
        StorageLayout.CheckEntry(path);
        await using var stream = Open(path);
        return stream.Length == length && await HashAsync(stream, ct) == expected;
    }
}
