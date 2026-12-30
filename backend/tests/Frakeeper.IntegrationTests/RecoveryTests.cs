using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Media;
using Frakeeper.Infrastructure.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frakeeper.IntegrationTests;

public sealed class RecoveryTests
{
    private static WebApplicationFactory<Program> Create(LibraryHost host, IVerifiedWriter? copy = null,
        IMoveCleanup? cleanup = null) =>
        host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()));
            if (copy != null) services.Replace(ServiceDescriptor.Singleton(copy));
            if (cleanup != null) services.Replace(ServiceDescriptor.Singleton(cleanup));
        }));

    [Theory]
    [InlineData("partial", "Copy")]
    [InlineData("published", "Copy")]
    [InlineData("partial", "Move")]
    [InlineData("published", "Move")]
    [InlineData("cleanup", "Move")]
    public async Task Restart_recovers_intent_without_double_receipts(string stage, string mode)
    {
        await using var host = new LibraryHost { MoveEnabled = true };
        TestFiles.Write(host.Inbox, "stable.jpg", [1, 5, 6, 8, 2]);
        var before = Controls.Digests(host.Inbox);
        var barrier = new StopAt(stage);
        var idempotencyKey = Guid.NewGuid();
        long batch;
        Guid token;
        await using (var first = Create(host, stage == "cleanup" ? null : barrier, stage == "cleanup" ? barrier : null))
        {
            using var client = await host.SignInOn(first);
            token = await client.Preview("ftp", mode);
            batch = await client.Submit(token, idempotencyKey);
            await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(before, Controls.Digests(host.Inbox));
        }
        await using var second = Create(host);
        using var owner = await host.SignInOn(second);
        Assert.Equal(batch, await owner.Submit(token, idempotencyKey));
        var result = await owner.Complete(batch);
        Assert.Equal(1, result.GetProperty("added").GetInt32());
        Assert.Equal(before, Controls.Digests(host.Archive));
        if (mode == "Move") Assert.Empty(Controls.Digests(host.Inbox));
        else Assert.Equal(before, Controls.Digests(host.Inbox));
        await using var db = second.OpenDatabase();
        Assert.Equal(1, await db.Batches.CountAsync());
        Assert.Equal(1, await db.Receipts.CountAsync());
        Assert.Equal(1, await db.Files.CountAsync());
        Assert.Equal(2, (await db.Jobs.SingleAsync(j => j.Kind == WorkKind.Import)).Attempts);
    }

    [Theory]
    [InlineData("Copy")]
    [InlineData("Move")]
    public async Task No_space_error_never_cleans_source(string mode)
    {
        await using var host = new LibraryHost { MoveEnabled = true };
        TestFiles.Write(host.Inbox, "stable.jpg", [1, 5, 6, 8, 2]);
        var before = Controls.Digests(host.Inbox);
        await using var first = Create(host, new StopAt("full"));
        using var client = await host.SignInOn(first);
        var batch = await client.Import("ftp", mode, false);
        Assert.Equal("storageError", batch.GetProperty("issues")[0].GetProperty("code").GetString());
        Assert.Equal(before, Controls.Digests(host.Inbox));
        await using var db = first.OpenDatabase();
        Assert.Equal(0, await db.Files.CountAsync());
    }

    [Fact]
    public async Task Invalid_database_returns_diagnostics_and_leaves_sources_alone()
    {
        await using var host = new LibraryHost();
        TestFiles.Write(host.Inbox, "stable.jpg", [1, 2]);
        Directory.CreateDirectory(Path.Combine(host.Home, "state"));
        await File.WriteAllTextAsync(Path.Combine(host.Home, "state", "catalogue.sqlite"), new string('x', 8192));
        using var client = host.CreateClient();
        var error = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.Contains("catalogueUnavailable", await error.Content.ReadAsStringAsync());
        Assert.False(Directory.Exists(host.Archive));
        Assert.Single(Controls.Digests(host.Inbox));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Periodic_scan_finds_new_files_while_excluding_incomplete_uploads(bool fileEvents)
    {
        await using var host = new LibraryHost();
        host.Overrides["UseFileSystemWatcher"] = fileEvents.ToString();
        await using var factory = Create(host);
        TestFiles.Write(host.Inbox, ".sftpgo-upload.part.jpg", [1]);
        TestFiles.Write(host.Inbox, "empty.jpg", []);
        TestFiles.Write(host.Inbox, "growing.jpg", [1], fresh: true);
        using var client = await host.SignInOn(factory);
        var watch = await client.Put("sources/ftp/watch", new { mode = "Copy", enabled = true });
        Assert.True(watch.GetProperty("watching").GetBoolean());
        var megabyte = new byte[1024 * 1024];
        for (var i = 0; i < 10; i++)
        {
            await using var part = new FileStream(Path.Combine(host.Inbox, "growing.jpg"), FileMode.Append, FileAccess.Write);
            await part.WriteAsync(megabyte);
            await part.FlushAsync();
            await Task.Delay(170);
        }
        Assert.Empty((await client.Get("imports")).EnumerateArray());
        var start = DateTime.UtcNow;
        while ((await client.Get("imports")).GetArrayLength() == 0)
        {
            Assert.True((DateTime.UtcNow - start).TotalSeconds < 15);
            await Task.Delay(250);
        }
        var batch = (await client.Get("imports"))[0];
        await client.Complete(batch.GetProperty("id").GetInt64());
        Assert.Equal(1, batch.GetProperty("total").GetInt32());
        Assert.Single(Controls.Digests(host.Archive));
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.Equal(1, (await client.Get("imports")).GetArrayLength());
        await client.Put("sources/ftp/watch", new { mode = "Copy", enabled = false });
    }

    private sealed class StopAt(string stage) : IVerifiedWriter, IMoveCleanup
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task CopyAsync(string source, string destinationRoot, string relative, Guid nonce, string hash,
            long bytes, CancellationToken ct)
        {
            if (stage == "full") throw new IOException("Simulated storage limit");
            var target = StorageLayout.Resolve(destinationRoot, relative);
            var parent = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(parent);
            if (stage == "partial") await File.WriteAllBytesAsync(Path.Combine(parent, $".frakeeper-{nonce:N}.partial"), [8], ct);
            else File.Copy(source, target);
            await WaitAsync(ct);
        }

        public Task CleanAsync(Receipt receipt, string primaryRelative, CancellationToken ct) => WaitAsync(ct);

        private Task WaitAsync(CancellationToken ct)
        {
            Reached.SetResult();
            return Task.Delay(Timeout.Infinite, ct);
        }
    }
}
