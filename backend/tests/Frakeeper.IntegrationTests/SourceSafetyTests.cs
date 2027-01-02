using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Application;
using Frakeeper.Infrastructure.Media;
using Frakeeper.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frakeeper.IntegrationTests;

public sealed class SourceSafetyTests
{
    [Fact]
    public async Task Camera_watch_is_seeded_only_once_and_never_undoes_the_owner_choice()
    {
        await using var host = new LibraryHost();
        host.Overrides["Sources:0:WatchOnFirstRun"] = "true";
        await using (var app = host.WithWebHostBuilder(_ => { }))
        {
            using var owner = await host.SignInOn(app);
            var sources = await owner.Get("sources");
            Assert.True(sources[0].GetProperty("watching").GetBoolean());
            Assert.False(sources[1].GetProperty("watching").GetBoolean());
            Assert.Equal("Copy", sources[0].GetProperty("mode").GetString());
            await owner.Put("sources/ftp/watch", new { enabled = false, mode = "Copy" });
        }
        using var reopened = await host.SignIn();
        Assert.False((await reopened.Get("sources"))[0].GetProperty("watching").GetBoolean());
    }

    [Fact]
    public async Task Changed_first_location_does_not_hide_another_verified_indexed_copy()
    {
        await using var host = new LibraryHost();
        await using var app = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        byte[] expected = [10, 20, 30];
        TestFiles.Write(host.Card, "first.jpg", expected);
        TestFiles.Write(host.Inbox, "second.jpg", expected);
        using var owner = await host.SignInOn(app);
        await owner.Import("card", "Index");
        await owner.Import("ftp", "Index");
        await app.IdleAsync();
        var first = Path.Combine(host.Card, "first.jpg");
        var stamp = File.GetLastWriteTimeUtc(first);
        await File.WriteAllBytesAsync(first, [30, 20, 10]);
        File.SetLastWriteTimeUtc(first, stamp);

        var shot = Assert.Single((await owner.Get("captures")).GetProperty("items").EnumerateArray());
        var asset = (await owner.Get("captures/" + shot.GetProperty("id").GetInt64())).GetProperty("assets")[0];
        Assert.Equal("ftp", asset.GetProperty("sourceId").GetString());
        Assert.Equal("second.jpg", asset.GetProperty("path").GetString());
        Assert.Equal(expected, await owner.GetByteArrayAsync($"/api/media/{asset.GetProperty("id").GetInt64()}/original"));
    }

    [Fact]
    public async Task A_different_card_with_the_same_stamp_is_not_the_rated_original()
    {
        await using var host = new LibraryHost();
        await using var app = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        const string name = "frame.JPG";
        byte[] expected = [1, 2, 3];
        TestFiles.Write(host.Card, name, expected);
        var file = Path.Combine(host.Card, name);
        var stamp = File.GetLastWriteTimeUtc(file);
        using var owner = await host.SignInOn(app);
        await owner.Import("card", "Index");
        await app.IdleAsync();
        var shot = Assert.Single((await owner.Get("captures")).GetProperty("items").EnumerateArray());
        var detail = "captures/" + shot.GetProperty("id").GetInt64();
        var original = $"/api/media/{shot.GetProperty("assetId").GetInt64()}/original";
        await owner.Put(detail + "/decision", new { version = shot.GetProperty("version").GetInt64(), stars = 4 });

        var detached = Path.Combine(host.Home, "detached");
        Directory.Move(host.Card, detached);
        Directory.CreateDirectory(host.Card);
        TestFiles.Write(host.Card, name, [3, 2, 1]);
        File.SetLastWriteTimeUtc(file, stamp);
        using var blocked = await owner.GetAsync(original);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("changed", (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.False((await owner.Get(detail)).GetProperty("assets")[0].GetProperty("available").GetBoolean());

        Directory.Move(host.Card, Path.Combine(host.Home, "other"));
        Directory.Move(detached, host.Card);
        var restored = await owner.Get(detail);
        Assert.True(restored.GetProperty("assets")[0].GetProperty("available").GetBoolean());
        Assert.Equal(4, restored.GetProperty("capture").GetProperty("stars").GetInt32());
        Assert.Equal(expected, await owner.GetByteArrayAsync(original));
        Assert.False(Directory.Exists(host.Archive));
    }

    [Fact]
    public async Task Matching_stems_and_seconds_do_not_pair_two_camera_bodies()
    {
        await using var host = new LibraryHost();
        TestFiles.Write(host.Inbox, "PAIR.JPG", [3, 5, 6]);
        TestFiles.Write(host.Card, "PAIR.ARW", [7, 9]);
        await using var app = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new DifferentCameras()))));
        using var owner = await host.SignInOn(app);
        await owner.Import();
        await owner.Import("card");
        var items = (await owner.Get("captures")).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.All(items, item => Assert.Single(item.GetProperty("kinds").EnumerateArray()));
        Assert.Equal(2, Controls.Digests(host.Archive).Length);
    }

    private sealed class DifferentCameras : IMediaReader
    {
        public Task<Domain.Layout.MediaFacts> ReadAsync(string path, Domain.Layout.MediaKind kind, Stream input,
            CancellationToken ct) => Task.FromResult(new Domain.Layout.MediaFacts(
                "2024-12-29T00:01:02.103", "+03:00", "Exif", "Test", CameraKey: kind.ToString()));
    }

    [Fact]
    public async Task A_missing_embedded_jpeg_does_not_remove_the_raw_asset()
    {
        await using var host = new LibraryHost();
        // Empty little-endian TIFF directory with no PreviewImage, JpgFromRaw or ThumbnailImage.
        TestFiles.Write(host.Card, "unavailable.ARW", [73, 73, 42, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        using var owner = await host.SignIn();
        await owner.Import("card");
        await host.IdleAsync();
        var items = (await owner.Get("captures")).GetProperty("items");
        var card = Assert.Single(items.EnumerateArray());
        var detail = await owner.Get("captures/" + card.GetProperty("id").GetInt64());
        Assert.False(detail.GetProperty("assets")[0].GetProperty("hasPreview").GetBoolean());
        Assert.Equal(Controls.Digests(host.Card), Controls.Digests(host.Archive));
    }

    [Fact]
    public async Task Private_roots_are_not_exposed_and_an_offline_library_is_not_recreated()
    {
        await using var host = new LibraryHost();
        var layout = new StorageLayout(new LibraryOptions { Home = host.Home, Library = host.Archive });
        Assert.Throws<InvalidOperationException>(() => layout.ProtectWebRoot(host.Home));
        Assert.Throws<InvalidOperationException>(() => layout.ProtectWebRoot(Path.Combine(host.Archive, "wwwroot")));
        host.Overrides["Library"] = host.Archive;
        TestFiles.Write(host.Inbox, "incoming.jpg", [1, 2, 3]);
        await using var app = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        using var owner = await host.SignInOn(app);
        var result = await owner.Import(success: false);
        Assert.Equal("archiveOffline", result.GetProperty("issues")[0].GetProperty("code").GetString());
        Assert.False(Directory.Exists(host.Archive));
        Assert.True(File.Exists(Path.Combine(host.Inbox, "incoming.jpg")));
    }

    [Fact]
    public async Task Move_cannot_forget_a_required_replica_after_reconfiguration()
    {
        await using var host = new LibraryHost { MoveEnabled = true, ReplicaEnabled = true };
        TestFiles.Write(host.Inbox, "incoming.jpg", [1, 2, 3]);
        var before = Controls.Digests(host.Inbox);
        long batchId;
        await using (var first = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader())))))
        {
            using var owner = await host.SignInOn(first);
            var result = await owner.Import(mode: "Move", success: false);
            batchId = result.GetProperty("id").GetInt64();
            Assert.Equal("backupOffline", result.GetProperty("issues")[0].GetProperty("code").GetString());
        }
        host.ReplicaEnabled = false;
        using var after = await host.SignIn();
        await after.Post($"imports/{batchId}/retry", new { });
        var retry = await after.Complete(batchId, false);
        Assert.Equal("backupOffline", retry.GetProperty("issues")[0].GetProperty("code").GetString());
        Assert.Equal(before, Controls.Digests(host.Inbox));
        Assert.Equal(before, Controls.Digests(host.Archive));
    }

    [Fact]
    public async Task Paths_must_not_escape_an_authorized_root()
    {
        await using var host = new LibraryHost();
        foreach (var name in new[] { "/", "/etc", "../library", "sub/../outside", "D:/folder", "folder//item", "a:b" })
            Assert.Throws<LibraryError>(() => StorageLayout.Resolve(host.Inbox, name));
        var linked = Path.Combine(host.Inbox, "outside");
        if (OperatingSystem.IsWindows())
        {
            // Junctions exercise the same reparse-point boundary without a symlink privilege.
            var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var start = new System.Diagnostics.ProcessStartInfo(powershell) { UseShellExecute = false, CreateNoWindow = true };
            start.Environment["TEST_LINK"] = linked;
            start.Environment["TEST_CARD"] = host.Card;
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command",
                "$null = New-Item -ItemType Junction -Path $env:TEST_LINK -Target $env:TEST_CARD -ErrorAction Stop" })
                start.ArgumentList.Add(arg);
            using var proc = System.Diagnostics.Process.Start(start)!;
            await proc.WaitForExitAsync();
            Assert.Equal(0, proc.ExitCode);
        }
        else Directory.CreateSymbolicLink(linked, host.Card);
        try
        {
            Assert.Throws<LibraryError>(() => StorageLayout.Resolve(host.Inbox, "outside/item.JPG"));
            using var client = await host.SignIn();
            using var bad = await client.GetAsync("/api/sources/ftp/folders?path=outside");
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            var preview = await client.Post("imports/preview", new { sourceId = "ftp" });
            Assert.Equal("linked", preview.GetProperty("items")[0].GetProperty("reason").GetString());
            Assert.False(Directory.Exists(host.Archive));
        }
        finally { Directory.Delete(linked); }
    }

    [Fact]
    public async Task Unreadable_media_or_empty_inputs_do_not_create_captures()
    {
        await using var host = new LibraryHost();
        TestFiles.Write(host.Card, "truncated.jpg", [255, 216, 1, 2]);
        TestFiles.Write(host.Card, "empty.jpg", []);
        TestFiles.Write(host.Card, "broken.xmp", "<!DOCTYPE a><a/>"u8.ToArray());
        using var owner = await host.SignIn();
        var result = await owner.Import("card");
        Assert.Equal(3, result.GetProperty("skipped").GetInt32());
        Assert.Equal(0, result.GetProperty("captures").GetInt32());
        Assert.False(Directory.Exists(host.Archive));
        Assert.Equal(3, Controls.Digests(host.Card).Length);
        using var old = await owner.PostAsJsonAsync("/api/imports", new { token = Guid.NewGuid(), requestId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, old.StatusCode);
        Assert.Equal("planExpired", (await old.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
