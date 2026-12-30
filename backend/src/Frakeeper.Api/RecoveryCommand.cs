using Frakeeper.Application;
using Frakeeper.Infrastructure.Storage;

namespace Frakeeper.Api;

internal static class RecoveryCommand
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length is not (4 or 5))
        {
            Console.Error.WriteLine("Usage: Frakeeper.Api restore SNAPSHOT REPLICA NEW_HOME [Originals/relative/path]");
            return 2;
        }
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        try
        {
            var count = await OfflineRestore.RestoreAsync(args[1], args[2], args[3], args.ElementAtOrDefault(4), cancel.Token);
            Console.WriteLine($"Restored the catalogue and {count} verified file(s). Watches are disabled.");
            return 0;
        }
        catch (Exception ex)
        {
            var code = ex is LibraryError error ? error.Code : ex.GetType().Name;
            Console.Error.WriteLine($"Restore stopped ({code}). Check the snapshot, replica and new destination before retrying.");
            return 1;
        }
    }
}
