using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.IntegrationTests;

public sealed class ReviewTests
{
    [BenchFact]
    public async Task Owner_edits_are_versioned_independent_and_survive_reclassification()
    {
        await using var host = new LibraryHost();
        Controls.Copy("controls/focus", host.Inbox);
        Controls.Copy("controls/variant", Path.Combine(host.Inbox, "variants"));
        using var owner = await host.SignIn();
        await owner.Import();
        await host.IdleAsync();
        var before = Controls.Digests(host.Archive);
        var library = await owner.Get("captures");
        var cards = library.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(12, cards.Length);
        JsonElement Card(string name) => cards.Single(c => c.GetProperty("name").GetString() == name);
        var original = Card("ORIGINAL.JPG");
        var mono = Card("MONO.JPG");
        var id = original.GetProperty("id").GetInt64();
        var other = mono.GetProperty("id").GetInt64();
        var display = mono.GetProperty("assetId").GetInt64();
        var detail = await owner.Get($"captures/{id}");
        var relation = detail.GetProperty("variants").EnumerateArray()
            .Single(v => v.GetProperty("other").GetProperty("id").GetInt64() == other).GetProperty("id").GetInt64();
        var originalVersion = original.GetProperty("version").GetInt64();
        using var refused = await owner.PutAsJsonAsync($"/api/captures/{id}/decision", new
        {
            version = originalVersion,
            displayAssetId = display
        });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var linked = await owner.PutAsJsonAsync($"/api/variants/{relation}", new { state = "Confirmed" });
        Assert.Equal(HttpStatusCode.NoContent, linked.StatusCode);
        using var stale = await owner.PutAsJsonAsync($"/api/captures/{id}/decision", new { version = originalVersion, stars = 2 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var after = await owner.Get($"captures/{id}");
        var updated = await owner.Put($"captures/{id}/decision", new
        {
            version = after.GetProperty("capture").GetProperty("version").GetInt64(),
            stars = 5,
            tags = new[] { "отбор", "пейзаж" },
            verdict = "Pick",
            displayAssetId = display
        });
        var selected = updated.GetProperty("capture");
        Assert.Equal(display, selected.GetProperty("assetId").GetInt64());
        Assert.Equal(5, selected.GetProperty("stars").GetInt32());
        Assert.True(selected.GetProperty("manual").GetBoolean());
        var filter = await owner.Get("captures?tag=" + Uri.EscapeDataString("пейзаж") + "&verdict=Pick");
        Assert.Single(filter.GetProperty("items").EnumerateArray());
        var creator = Card("CHART11.JPG");
        var alt = creator.GetProperty("id").GetInt64();
        var decision = await owner.Put($"captures/{alt}/decision", new
        {
            version = creator.GetProperty("version").GetInt64(),
            stars = 4,
            makeLeader = true,
            verdict = "Highlight"
        });
        Assert.True(decision.GetProperty("capture").GetProperty("leader").GetBoolean());
        using var reanalyze = await owner.PostAsJsonAsync($"/api/captures/{alt}/reanalyze", new { });
        Assert.Equal(HttpStatusCode.Accepted, reanalyze.StatusCode);
        await host.IdleAsync();
        var persisted = (await owner.Get($"captures/{alt}")).GetProperty("capture");
        Assert.True(persisted.GetProperty("leader").GetBoolean());
        Assert.Equal(4, persisted.GetProperty("stars").GetInt32());
        var reverted = (await owner.Post($"captures/{alt}/undo", new { })).GetProperty("capture");
        Assert.False(reverted.GetProperty("leader").GetBoolean());
        Assert.Equal(0, reverted.GetProperty("stars").GetInt32());
        var group = reverted.GetProperty("groupId").GetInt64();
        using var split = await owner.DeleteAsync("/api/groups/" + group);
        Assert.Equal(HttpStatusCode.NoContent, split.StatusCode);
        await host.IdleAsync();
        Assert.Equal(JsonValueKind.Null, (await owner.Get($"captures/{alt}")).GetProperty("capture").GetProperty("groupId").ValueKind);
        using var recombine = await owner.PostAsJsonAsync("/api/groups", new
        {
            ids = new[] { alt, Card("CHART13.JPG").GetProperty("id").GetInt64() }
        });
        Assert.Equal(HttpStatusCode.NoContent, recombine.StatusCode);
        await host.IdleAsync();
        Assert.Equal(2, (await owner.Get($"captures/{alt}")).GetProperty("members").GetArrayLength());
        using var dismiss = await owner.PutAsJsonAsync($"/api/variants/{relation}", new { state = "Dismissed" });
        Assert.Equal(HttpStatusCode.NoContent, dismiss.StatusCode);
        await owner.Put("settings", new { burstGapSeconds = 1.1 });
        await host.IdleAsync();
        var final = await owner.Get($"captures/{id}");
        Assert.DoesNotContain(final.GetProperty("variants").EnumerateArray(), v => v.GetProperty("id").GetInt64() == relation);
        Assert.Equal(original.GetProperty("assetId").GetInt64(), final.GetProperty("capture").GetProperty("assetId").GetInt64());
        Assert.Equal(before, Controls.Digests(host.Archive));
    }

    [BenchFact]
    public async Task New_raw_cannot_overwrite_ratings_album_versions_or_pinned_assets()
    {
        await using var host = new LibraryHost { ReplicaEnabled = true };
        Directory.CreateDirectory(host.Backup);
        Controls.Copy("controls/first", host.Inbox);
        Controls.Copy("controls/card", host.Card);
        Controls.Copy("controls/focus", Path.Combine(host.Inbox, "focus"));
        using var owner = await host.SignIn();
        var first = await owner.Import();
        await host.IdleAsync();
        var page = await owner.Get("captures?limit=2");
        var cursor = page.GetProperty("next").GetString();
        Assert.NotNull(cursor);
        var next = await owner.Get("captures?limit=2&after=" + cursor);
        Assert.Empty(page.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("id").GetInt64())
            .Intersect(next.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("id").GetInt64())));
        var shot = (await owner.Get("captures?search=pair")).GetProperty("items")[0];
        var id = shot.GetProperty("id").GetInt64();
        var jpg = shot.GetProperty("assetId").GetInt64();
        var version = shot.GetProperty("version").GetInt64();
        var secondId = page.GetProperty("items")[0].GetProperty("id").GetInt64();
        await owner.Put($"captures/{id}/decision", new { version, stars = 5, verdict = "Highlight", tags = new[] { "travel" } });
        var albumIds = new List<long>();
        foreach (var name in new[] { "Personal", "Portfolio" })
        {
            var a = (await owner.Post("albums", new { name })).GetProperty("album");
            var albumId = a.GetProperty("id").GetInt64();
            albumIds.Add(albumId);
            await owner.Put("albums/" + albumId, new
            {
                version = 1,
                name,
                coverId = id,
                items = new object[] { new { captureId = id, assetId = jpg }, new { captureId = secondId } }
            });
        }
        var card = await owner.Import("card");
        Assert.Equal(2, card.GetProperty("added").GetInt32());
        await host.IdleAsync();
        var detail = await owner.Get($"captures/{id}");
        Assert.Equal(3, detail.GetProperty("assets").GetArrayLength());
        Assert.Equal(5, detail.GetProperty("capture").GetProperty("stars").GetInt32());
        var raw = detail.GetProperty("assets").EnumerateArray().Single(a => a.GetProperty("kind").GetString() == "Raw");
        var rawId = raw.GetProperty("id").GetInt64();
        var changed = await owner.Put($"captures/{id}/decision", new
        {
            version = detail.GetProperty("capture").GetProperty("version").GetInt64(),
            displayAssetId = rawId,
            primaryAssetId = rawId
        });
        Assert.Equal(rawId, changed.GetProperty("capture").GetProperty("assetId").GetInt64());
        await owner.Put("albums/" + albumIds[0], new
        {
            version = 2,
            name = "Edited",
            coverId = secondId,
            items = new object[] { new { captureId = secondId }, new { captureId = id } }
        });
        var other = await owner.Get("albums/" + albumIds[1]);
        Assert.Equal(id, other.GetProperty("items")[0].GetProperty("capture").GetProperty("id").GetInt64());
        Assert.Equal(jpg, other.GetProperty("album").GetProperty("coverAssetId").GetInt64());
        var stats = await owner.Get("stats");
        Assert.Equal(10, stats.GetProperty("captures").GetInt32());
        Assert.Equal(12, stats.GetProperty("files").GetInt32());
        Assert.Equal(1, stats.GetProperty("duplicates").GetInt32());
        Assert.Equal(12, stats.GetProperty("backup").GetProperty("verified").GetInt32());
        Assert.Equal(Controls.Digests(host.Archive), Controls.Digests(host.Backup));
        var request = await owner.PostAsJsonAsync("/api/storage/snapshot", new { });
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        await host.IdleAsync();
        var snapshot = Assert.Single(Directory.GetFiles(Path.Combine(host.Backup, "snapshots"), "*.sqlite"));
        await using var restored = new LibraryHost();
        Directory.CreateDirectory(Path.Combine(restored.Home, "state"));
        File.Copy(snapshot, Path.Combine(restored.Home, "state", "catalogue.sqlite"));
        var relative = detail.GetProperty("assets").EnumerateArray().Single(a => a.GetProperty("id").GetInt64() == jpg)
            .GetProperty("path").GetString()!;
        var target = Path.Combine(restored.Archive, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(Path.Combine(host.Backup, relative), target);
        using var recovered = await restored.SignIn();
        Assert.Equal(2, (await recovered.Get("albums")).GetArrayLength());
        Assert.Equal(5, (await recovered.Get($"captures/{id}")).GetProperty("capture").GetProperty("stars").GetInt32());
        Assert.Equal(await File.ReadAllBytesAsync(target), await recovered.GetByteArrayAsync($"/api/media/{jpg}/original"));

        // Corruption must be reported without silently replacing the other copy.
        var replica = Path.Combine(host.Backup, relative);
        await using (var stream = File.OpenWrite(replica)) stream.WriteByte(0);
        using var verify = await owner.PostAsJsonAsync("/api/storage/verify", new { });
        verify.EnsureSuccessStatusCode();
        await host.IdleAsync();
        var status = (await owner.Get("stats")).GetProperty("backup");
        Assert.Equal(1, status.GetProperty("issues").GetInt32());
        Assert.Equal(0, (await File.ReadAllBytesAsync(replica))[0]);
        Assert.Equal(255, (await File.ReadAllBytesAsync(Path.Combine(host.Archive, relative)))[0]);
    }

    [BenchFact]
    public async Task External_locations_can_be_detached_and_restored_without_losing_choices()
    {
        await using var host = new LibraryHost();
        Controls.Copy("controls/first", host.Card);
        using var owner = await host.SignIn();
        await owner.Import("card", "Index");
        await host.IdleAsync();
        var card = (await owner.Get("captures")).GetProperty("items")[0];
        var id = card.GetProperty("id").GetInt64();
        await owner.Put($"captures/{id}/decision", new { version = card.GetProperty("version").GetInt64(), stars = 3 });
        var offline = Path.Combine(host.Home, "detached");
        Directory.Move(host.Card, offline);
        Assert.False((await owner.Get($"captures/{id}")).GetProperty("assets")[0].GetProperty("available").GetBoolean());
        Assert.False((await owner.Get("sources"))[1].GetProperty("online").GetBoolean());
        Directory.Move(offline, host.Card);
        await owner.Import("card", "Index");
        var restored = await owner.Get($"captures/{id}");
        Assert.Equal(3, restored.GetProperty("capture").GetProperty("stars").GetInt32());
        Assert.True(restored.GetProperty("assets")[0].GetProperty("available").GetBoolean());
        Assert.False(Directory.Exists(host.Archive));
    }
}
