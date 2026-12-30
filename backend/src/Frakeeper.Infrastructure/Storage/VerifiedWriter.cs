using System.Security.Cryptography;
using Frakeeper.Application;
using Frakeeper.Infrastructure.Data;

namespace Frakeeper.Infrastructure.Storage;

public interface IVerifiedWriter
{
    Task CopyAsync(string source, string destinationRoot, string relative, Guid nonce,
        string expectedHash, long expectedBytes, CancellationToken ct);
}

/// <summary>Publish only an independently re-read copy. The scratch name belongs to one persisted intent.</summary>
internal sealed class VerifiedWriter : IVerifiedWriter
{
    public async Task CopyAsync(string source, string destinationRoot, string relative, Guid nonce,
        string expectedHash, long expectedBytes, CancellationToken ct)
    {
        var target = StorageLayout.Resolve(destinationRoot, relative);
        if (File.Exists(target))
        {
            if (await FileIntegrity.MatchesAsync(target, expectedHash, expectedBytes, ct)) return;
            throw new LibraryError("conflict", 409);
        }
        StorageLayout.CreatePrivate(Path.GetDirectoryName(target)!);
        var parent = relative[..relative.LastIndexOf('/')];
        var scratch = StorageLayout.Resolve(destinationRoot, $"{parent}/.frakeeper-{nonce:N}.partial");
        // A killed worker can leave an incomplete scratch file. Never truncate a published file or follow a link.
        if (File.Exists(scratch)) File.Delete(scratch);
        await using (var input = FileIntegrity.Open(source))
        await using (var output = new FileStream(scratch, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            if (input.Length != expectedBytes) throw new LibraryError("changed", 409);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[128 * 1024];
            long copied = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) != 0)
            {
                copied += read;
                if (copied > expectedBytes) throw new LibraryError("changed", 409);
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
            }
            if (copied != expectedBytes || Convert.ToHexStringLower(hash.GetHashAndReset()) != expectedHash)
                throw new LibraryError("changed", 409);
            await output.FlushAsync(ct);
            output.Flush(flushToDisk: true);
        }
        if (!await FileIntegrity.MatchesAsync(scratch, expectedHash, expectedBytes, ct))
            throw new LibraryError("damaged", 409);
        ct.ThrowIfCancellationRequested();
        target = StorageLayout.Resolve(destinationRoot, relative);
        File.Move(scratch, target, overwrite: false);
    }
}

public interface IMoveCleanup
{
    Task CleanAsync(Receipt receipt, string primaryRelative, CancellationToken ct);
}

internal sealed class MoveCleanup(StorageLayout storage) : IMoveCleanup
{
    public async Task CleanAsync(Receipt receipt, string primaryRelative, CancellationToken ct)
    {
        var source = storage.Source(receipt.SourceId);
        if (!source.AllowMove || receipt.FileId == null || receipt.State != ReceiptState.Committed
            || receipt.Batch.Mode != Domain.Layout.ImportMode.Move || receipt.Hash == null)
            throw new LibraryError("modeDenied", 403);
        if (!await FileIntegrity.MatchesAsync(StorageLayout.Resolve(storage.Library, primaryRelative),
                receipt.Hash, receipt.Bytes, ct)) throw new LibraryError("damaged", 409);
        if (receipt.Batch.BackupRequired && storage.Backup == null) throw new LibraryError("backupOffline", 409);
        if (storage.Backup != null && !await FileIntegrity.MatchesAsync(
                StorageLayout.Resolve(storage.Backup, primaryRelative), receipt.Hash, receipt.Bytes, ct))
            throw new LibraryError("backupOffline", 409);
        if (!StorageLayout.Online(source.Root)) throw new LibraryError("offline", 409);
        var original = StorageLayout.Resolve(source.Root, receipt.Path);
        var folder = receipt.Path.Contains('/') ? receipt.Path[..receipt.Path.LastIndexOf('/')] : "";
        var quarantine = StorageLayout.Resolve(source.Root, StorageLayout.Append(folder, $".frakeeper-{receipt.Nonce:N}.pending"));
        if (!File.Exists(quarantine))
        {
            if (!File.Exists(original)) return; // Cleanup may have completed before the receipt was acknowledged.
            if (!FileIntegrity.SameStamp(original, receipt.Bytes, receipt.Modified)
                || !await FileIntegrity.MatchesAsync(original, receipt.Hash, receipt.Bytes, ct))
                throw new LibraryError("changed", 409);
            ct.ThrowIfCancellationRequested();
            // Isolate exactly this directory entry. A new FTP upload at the same name must survive.
            File.Move(original, quarantine, overwrite: false);
        }
        try
        {
            if (!FileIntegrity.SameStamp(quarantine, receipt.Bytes, receipt.Modified)
                || !await FileIntegrity.MatchesAsync(quarantine, receipt.Hash, receipt.Bytes, ct))
                throw new LibraryError("changed", 409);
            ct.ThrowIfCancellationRequested();
            File.Delete(quarantine);
        }
        catch
        {
            if (!File.Exists(original) && File.Exists(quarantine)) File.Move(quarantine, original, overwrite: false);
            throw;
        }
    }
}
