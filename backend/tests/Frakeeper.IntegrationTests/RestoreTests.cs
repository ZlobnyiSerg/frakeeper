using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Application;
using Frakeeper.Infrastructure.Storage;

namespace Frakeeper.IntegrationTests;

public sealed class RestoreTests
{
    [BenchFact]
    public async Task Offline_restore_verifies_all_bytes_pauses_watches_and_never_overwrites()
    {
        await using var host = new LibraryHost { ReplicaEnabled = true };
        Directory.CreateDirectory(host.Backup);
        Controls.Copy("controls/card", host.Card);
        using var client = await host.SignIn();
        await client.Import("card");
        await host.IdleAsync();
        var album = (await client.Post("albums", new { name = "Published" })).GetProperty("album");
        var sharePath = $"albums/{album.GetProperty("id").GetInt64()}/share";
        await client.Put(sharePath, new { version = 1, mode = "Link", includeVideos = true });
        await client.Put("sources/ftp/watch", new { mode = "Copy", enabled = true });
        using var save = await client.PostAsJsonAsync("/api/storage/snapshot", new { });
        save.EnsureSuccessStatusCode();
        await host.IdleAsync();
        var snapshot = Assert.Single(Directory.GetFiles(Path.Combine(host.Backup, "snapshots"), "*.sqlite"));
        var home = Path.Combine(host.Home, "restored");
        var count = await OfflineRestore.RestoreAsync(snapshot, host.Backup, home, null, default);
        Assert.Equal(3, count);
        Assert.Equal(Controls.Digests(host.Card), Controls.Digests(Path.Combine(home, "library")));
        await Assert.ThrowsAsync<LibraryError>(() => OfflineRestore.RestoreAsync(snapshot, host.Backup, home, null, default));
        await using var second = new LibraryHost();
        second.Overrides["Home"] = home;
        using var visitor = await second.SignIn();
        var restoredAccess = await visitor.Get(sharePath);
        Assert.Equal(JsonValueKind.Null, restoredAccess.GetProperty("url").ValueKind);
        Assert.False(restoredAccess.GetProperty("includeVideos").GetBoolean());
        Assert.False((await visitor.Get("sources"))[0].GetProperty("watching").GetBoolean());
        var assets = (await visitor.Get("captures/1")).GetProperty("assets").EnumerateArray().ToArray();
        Assert.All(assets, asset => Assert.True(asset.GetProperty("available").GetBoolean()));
        var path = assets.Single(a => a.GetProperty("kind").GetString() == "Jpeg").GetProperty("path").GetString()!;
        var single = Path.Combine(host.Home, "single");
        Assert.Equal(1, await OfflineRestore.RestoreAsync(snapshot, host.Backup, single, path, default));
        Assert.Single(Controls.Digests(Path.Combine(single, "library")));
        await File.WriteAllBytesAsync(Path.Combine(host.Backup, path), [42]);
        var damaged = Path.Combine(host.Home, "damaged");
        await Assert.ThrowsAsync<LibraryError>(() => OfflineRestore.RestoreAsync(snapshot, host.Backup, damaged, null, default));
        Assert.False(File.Exists(Path.Combine(damaged, "state", "catalogue.sqlite")));
        Assert.Equal(Controls.Digests(host.Card), Controls.Digests(host.Archive));
    }
}
