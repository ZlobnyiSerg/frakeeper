using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Media;
using Frakeeper.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frakeeper.IntegrationTests;

public sealed class ImportTests
{
    [BenchFact]
    public async Task Card_before_and_after_ftp_keeps_one_capture_and_all_assets()
    {
        foreach (var reverse in new[] { false, true })
        {
            await using var host = new LibraryHost();
            Controls.Copy("controls/first", host.Inbox);
            Controls.Copy("controls/card", host.Card);
            var before = Controls.Digests(host.Card);
            using var client = await host.SignIn();
            var first = await client.Import(reverse ? "card" : "ftp");
            Assert.Equal(reverse ? 3 : 1, first.GetProperty("added").GetInt32());
            Assert.Equal(1, first.GetProperty("captures").GetInt32());
            var second = await client.Import(reverse ? "ftp" : "card");
            Assert.Equal(reverse ? 0 : 2, second.GetProperty("added").GetInt32());
            Assert.Equal(1, second.GetProperty("duplicates").GetInt32());
            var replay = await client.Import("card");
            Assert.Equal(0, replay.GetProperty("added").GetInt32());
            Assert.Equal(3, replay.GetProperty("duplicates").GetInt32());
            Assert.Equal(1, replay.GetProperty("captures").GetInt32());
            Assert.Equal(before, Controls.Digests(host.Card));
            Assert.Equal(before, Controls.Digests(host.Archive));
            await using var db = host.OpenDatabase();
            var shot = Assert.Single(await db.Captures.Include(x => x.Assets).ToListAsync());
            Assert.Equal(3, shot.Assets.Count);
            Assert.Equal("+01:00", shot.Facts.Offset);
            Assert.Equal(3, await db.Files.CountAsync());
            Assert.Equal(7, await db.Receipts.CountAsync());
        }
    }

    [Fact]
    public async Task Concurrent_keys_deduplicate_both_requests_and_originals()
    {
        await using var host = new LibraryHost();
        await using var factory = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        TestFiles.Write(host.Inbox, "A.JPG", [1, 2]);
        TestFiles.Write(host.Card, "B.JPG", [1, 2]);
        TestFiles.Write(host.Card, "a.jpg", [4]);
        using var client = await host.SignInOn(factory);
        var first = await client.Preview();
        var second = await client.Preview("card");
        var key = Guid.NewGuid();
        var ids = await Task.WhenAll(client.Submit(first, key), client.Submit(first, key), client.Submit(second));
        Assert.Equal(ids[0], ids[1]);
        var forbidden = await client.PostAsJsonAsync("/api/imports", new { token = second, requestId = key });
        Assert.Equal(HttpStatusCode.Conflict, forbidden.StatusCode);
        var batches = await Task.WhenAll(client.Complete(ids[0]), client.Complete(ids[2]));
        Assert.Equal(2, batches.Sum(b => b.GetProperty("added").GetInt32()));
        Assert.Equal(1, batches.Sum(b => b.GetProperty("duplicates").GetInt32()));
        Assert.Equal(2, Controls.Digests(host.Archive).Distinct().Count());
        Assert.Equal(2, (await client.Get("imports")).GetArrayLength());
        await using var db = factory.OpenDatabase();
        Assert.Equal(2, await db.Captures.CountAsync());
        Assert.Equal(2, await db.Locations.CountAsync());
        Assert.Equal(3, await db.Receipts.CountAsync(r => r.State == ReceiptState.Done));
    }

    [Fact]
    public async Task Changed_source_cannot_replace_the_reviewed_content()
    {
        await using var host = new LibraryHost();
        await using var factory = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        TestFiles.Write(host.Inbox, "item.jpg", [1, 2]);
        using var client = await host.SignInOn(factory);
        var plan = await client.Preview();
        var path = Path.Combine(host.Inbox, "item.jpg");
        var timestamp = File.GetLastWriteTimeUtc(path);
        await File.WriteAllBytesAsync(path, [2, 1]);
        File.SetLastWriteTimeUtc(path, timestamp);
        var batch = await client.Complete(await client.Submit(plan), false);
        Assert.Equal("changed", batch.GetProperty("issues")[0].GetProperty("code").GetString());
        Assert.False(File.Exists(Path.Combine(host.Archive, "Originals", "2024", "2024-12-29", "item.jpg")));
        Assert.Equal(new byte[] { 2, 1 }, await File.ReadAllBytesAsync(path));
        await using var db = factory.OpenDatabase();
        Assert.Empty(await db.Files.ToListAsync());
    }

    [Fact]
    public async Task Index_promotes_to_copy_and_preserves_every_source()
    {
        await using var host = new LibraryHost();
        await using var factory = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        TestFiles.Write(host.Inbox, "A.JPG", [7]);
        TestFiles.Write(host.Card, "A.JPG", [7]);
        using var client = await host.SignInOn(factory);
        await client.Import("card", "Index");
        Assert.False(Directory.Exists(host.Archive));
        var result = await client.Import();
        Assert.Equal(1, result.GetProperty("added").GetInt32());
        Assert.Equal(Controls.Digests(host.Inbox), Controls.Digests(host.Archive));
        Assert.Equal(Controls.Digests(host.Inbox), Controls.Digests(host.Card));
        await using var db = factory.OpenDatabase();
        Assert.Equal(1, await db.Files.CountAsync());
        Assert.Equal(2, await db.Locations.CountAsync());
        Assert.Equal(1, await db.Captures.CountAsync());
    }

    [Fact]
    public async Task Backup_failure_blocks_cleanup_and_edited_source_survives_retry()
    {
        await using var host = new LibraryHost { MoveEnabled = true, ReplicaEnabled = true };
        await using var factory = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        TestFiles.Write(host.Inbox, "original.jpg", [8, 2]);
        var before = Controls.Digests(host.Inbox);
        using var client = await host.SignInOn(factory);
        var result = await client.Import("ftp", "Move", false);
        Assert.Equal("backupOffline", result.GetProperty("issues")[0].GetProperty("code").GetString());
        Assert.False(Directory.Exists(host.Backup));
        Assert.Equal(before, Controls.Digests(host.Inbox));
        Assert.Equal(before, Controls.Digests(host.Archive));
        Directory.CreateDirectory(host.Backup);
        var id = result.GetProperty("id").GetInt64();
        TestFiles.Write(host.Inbox, "original.jpg", [4, 1]);
        await client.Post($"imports/{id}/retry", new { });
        var conflict = await client.Complete(id, false);
        Assert.Equal("changed", conflict.GetProperty("issues")[0].GetProperty("code").GetString());
        Assert.Equal(before, Controls.Digests(host.Backup));
        Assert.Equal(new byte[] { 4, 1 }, await File.ReadAllBytesAsync(Path.Combine(host.Inbox, "original.jpg")));
        await client.Import("ftp", "Move");
        Assert.Empty(Directory.GetFiles(host.Inbox));
        Assert.Equal(Controls.Digests(host.Archive), Controls.Digests(host.Backup));
        Assert.Equal(2, Controls.Digests(host.Archive).Length);
    }
}
