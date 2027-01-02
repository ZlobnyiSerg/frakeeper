using System.Diagnostics;
using Frakeeper.Application;

namespace Frakeeper.Infrastructure.Media;

internal static class MediaProcess
{
    public static async Task<byte[]> RunAsync(string binary, IEnumerable<string> arguments, CancellationToken ct,
        int maxBytes = 512 * 1024, int seconds = 20)
    {
        var start = new ProcessStartInfo(binary)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        start.Environment.Remove("Frakeeper__Password");
        start.Environment.Remove("Frakeeper__PasswordFile");
        foreach (var key in start.Environment.Keys.Where(k =>
                     k.StartsWith("Frakeeper__S3__", StringComparison.OrdinalIgnoreCase) ||
                     k.StartsWith("AWS_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start()) throw new LibraryError("toolUnavailable");
        }
        catch (System.ComponentModel.Win32Exception) { throw new LibraryError("toolUnavailable"); }
        process.StandardInput.Close();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
        try
        {
            using var output = new MemoryStream();
            var buffer = new byte[65536];
            int read;
            while ((read = await process.StandardOutput.BaseStream.ReadAsync(buffer, limit.Token)) > 0)
            {
                if (output.Length + read > maxBytes) throw new LibraryError("mediaLimit");
                output.Write(buffer, 0, read);
            }
            await process.WaitForExitAsync(limit.Token);
            await stderr;
            if (process.ExitCode != 0) throw new LibraryError("invalidMedia");
            return output.ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LibraryError("mediaTimeout");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }
}
