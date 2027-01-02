using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.IntegrationTests;

public sealed class SharingTests
{
    private static async Task<(long Id, long Version, long Asset)> CreateAsync(LibraryHost host, HttpClient owner)
    {
        using var sample = NetVips.Image.Black(100, 75);
        using var other = NetVips.Image.Black(60, 75);
        TestFiles.Write(host.Inbox, "private-name.jpg", sample.JpegsaveBuffer());
        TestFiles.Write(host.Inbox, "other.jpg", other.JpegsaveBuffer());
        await owner.Import();
        await host.IdleAsync();
        var shot = (await owner.Get("captures")).GetProperty("items")[0];
        var album = (await owner.Post("albums", new { name = "A quiet place" })).GetProperty("album");
        var id = album.GetProperty("id").GetInt64();
        var asset = shot.GetProperty("assetId").GetInt64();
        var edit = await owner.Put($"albums/{id}", new
        {
            name = "A quiet place", version = 1, items = new[] { new { captureId = shot.GetProperty("id").GetInt64(), assetId = asset } }
        });
        return (id, edit.GetProperty("album").GetProperty("version").GetInt64(), asset);
    }

    [Fact]
    public async Task Only_the_published_selection_is_readable_and_revocation_covers_media()
    {
        await using var host = new LibraryHost();
        using var owner = await host.SignIn();
        using var visitor = host.CreateClient();
        var (id, version, asset) = await CreateAsync(host, owner);
        var settings = $"albums/{id}/share";
        Assert.Equal(JsonValueKind.Null, (await owner.Get(settings)).GetProperty("url").ValueKind);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/" + settings)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/api/shared/{Guid.NewGuid()}")).StatusCode);
        var share = await owner.Put(settings, new { version, mode = "Link" });
        var token = Guid.Parse(share.GetProperty("url").GetString()!.Split('/').Last());
        var path = "shared/" + token;
        var gallery = await visitor.Get(path);
        Assert.Equal("A quiet place", gallery.GetProperty("name").GetString());
        Assert.False(gallery.GetProperty("locked").GetBoolean());
        Assert.Single(gallery.GetProperty("items").EnumerateArray());
        foreach (var text in new[] { "name.jpg", "other.jpg", "assetId", "captureId", "stars", "passwordHash", "Originals/" })
            Assert.DoesNotContain(text, gallery.ToString(), StringComparison.OrdinalIgnoreCase);
        var url = $"/api/{path}/0/preview";
        using var image = await visitor.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.True(image.Headers.CacheControl?.NoStore);
        Assert.Equal(await owner.GetByteArrayAsync($"/api/media/{asset}/preview"), await image.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/api/{path}/1/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/api/{path}/0/video")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"/api/media/{asset}/original")).StatusCode);
        using var stale = await owner.PutAsJsonAsync("/api/" + settings, new { version, mode = "Private" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        await owner.Put(settings, new { version = share.GetProperty("version").GetInt64(), mode = "Private" });
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/" + path)).StatusCode);
        Assert.Equal(2, Controls.Digests(host.Archive).Length);
    }

    [Fact]
    public async Task Public_origin_only_serves_the_guest_routes_and_excludes_the_owner_session()
    {
        await using var host = new LibraryHost();
        host.Overrides["PublicUrl"] = "https://gallery.example.test";
        using var owner = await host.SignIn();
        var (id, version, _) = await CreateAsync(host, owner);
        var share = await owner.Put($"albums/{id}/share", new { version, mode = "Link" });
        var url = new Uri(share.GetProperty("url").GetString()!);
        Assert.Equal("https://gallery.example.test", url.GetLeftPart(UriPartial.Authority));
        using var visitor = host.CreateClient();
        visitor.DefaultRequestHeaders.Host = url.Host;
        var path = "shared/" + url.Segments.Last();
        Assert.False((await visitor.Get(path)).GetProperty("locked").GetBoolean());
        using var preview = await visitor.GetAsync($"/api/{path}/0/preview");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Contains("noindex", preview.Headers.GetValues("X-Robots-Tag").Single());
        foreach (var route in new[] { "/", "/api/session", "/api/captures", "/api/albums", "/api/media/1/original", "/hubs/progress" })
            Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(route)).StatusCode);
    }

    [Fact]
    public async Task Reordering_an_album_updates_the_link_and_removed_positions_stop_serving_images()
    {
        await using var host = new LibraryHost();
        using var owner = await host.SignIn();
        using var visitor = host.CreateClient();
        var (id, version, _) = await CreateAsync(host, owner);
        var share = await owner.Put($"albums/{id}/share", new { version, mode = "Link" });
        var path = "shared/" + share.GetProperty("url").GetString()!.Split('/').Last();
        var items = (await owner.Get("captures")).GetProperty("items").EnumerateArray().ToArray();
        var placements = items.Reverse().Select(x => new { captureId = x.GetProperty("id").GetInt64() }).ToArray();
        await owner.Put($"albums/{id}", new
        {
            version = version + 1, name = "Current", items = placements, coverId = placements[1].captureId
        });
        var gallery = await visitor.Get(path);
        Assert.Equal(1, gallery.GetProperty("cover").GetInt32());
        Assert.Equal("Current", gallery.GetProperty("name").GetString());
        var first = items[1].GetProperty("assetId").GetInt64();
        Assert.Equal(await owner.GetByteArrayAsync($"/api/media/{first}/preview"),
            await visitor.GetByteArrayAsync($"/api/{path}/0/preview"));
        await owner.Put($"albums/{id}", new { version = version + 2, name = "Current", items = placements.Take(1) });
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/api/{path}/1/preview")).StatusCode);
    }

    [Fact]
    public async Task Password_unlock_is_scoped_to_one_link_and_is_invalidated_by_rotation_and_deletion()
    {
        await using var host = new LibraryHost();
        using var owner = await host.SignIn();
        using var visitor = host.CreateClient();
        var (id, version, _) = await CreateAsync(host, owner);
        var settings = $"albums/{id}/share";
        const string password = "only-for-this-album";
        var share = await owner.Put(settings, new { version, mode = "Password", password });
        Assert.DoesNotContain(password, share.ToString());
        await using (var db = host.OpenDatabase())
            Assert.DoesNotContain(password, (await db.Albums.SingleAsync()).SharePasswordHash!);
        var path = "shared/" + share.GetProperty("url").GetString()!.Split('/').Last();
        var locked = await visitor.Get(path);
        Assert.True(locked.GetProperty("locked").GetBoolean());
        Assert.DoesNotContain("A quiet place", locked.ToString());
        Assert.Empty(locked.GetProperty("items").EnumerateArray());
        var media = "/api/" + path + "/0/preview";
        Assert.Equal(HttpStatusCode.Forbidden, (await visitor.GetAsync(media)).StatusCode);
        var unlock = "/api/" + path + "/unlock";
        using var noCsrf = await visitor.PostAsJsonAsync(unlock, new { password });
        Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);
        visitor.DefaultRequestHeaders.Add("X-CSRF-Token", locked.GetProperty("csrfToken").GetString());
        using var wrong = await visitor.PostAsJsonAsync(unlock, new { password = "wrong" });
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        using var ok = await visitor.PostAsJsonAsync(unlock, new { password });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Contains("HttpOnly", string.Join("", ok.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync(media)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/captures")).StatusCode);
        var next = await owner.Put(settings, new { version = version + 1, mode = "Password", password });
        var nextPath = "shared/" + next.GetProperty("url").GetString()!.Split('/').Last();
        Assert.NotEqual(path, nextPath);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(media)).StatusCode);
        Assert.True((await visitor.Get(nextPath)).GetProperty("locked").GetBoolean());
        using var deleted = await owner.DeleteAsync("/api/albums/" + id);
        deleted.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/" + nextPath)).StatusCode);
    }
}
