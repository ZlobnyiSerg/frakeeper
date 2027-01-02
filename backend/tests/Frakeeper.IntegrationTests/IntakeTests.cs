using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Application.Sources;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frakeeper.IntegrationTests;

public sealed class IntakeTests
{
    [Fact]
    public async Task Camera_video_thumbnails_are_not_imported_as_stills()
    {
        await using var host = new LibraryHost();
        await using var app = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        var thumbnails = Directory.CreateDirectory(Path.Combine(host.Card, "PRIVATE", "M4ROOT", "THMBNL"));
        var ordinary = Directory.CreateDirectory(Path.Combine(host.Card, "THMBNL"));
        TestFiles.Write(thumbnails.FullName, "C0001T01.JPG", [1, 2]);
        TestFiles.Write(ordinary.FullName, "C0001T01.JPG", [3, 4]);
        using var owner = await host.SignInOn(app);
        var result = await owner.Import("card");
        Assert.Equal(1, result.GetProperty("added").GetInt32());
        Assert.Equal("cameraThumbnail", result.GetProperty("issues")[0].GetProperty("code").GetString());
        Assert.Equal(2, Controls.Digests(host.Card).Length);
    }

    [Fact]
    public async Task Private_routes_reject_anonymous_invalid_and_unsafe_requests()
    {
        await using var host = new LibraryHost();
        using var anon = host.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/sources")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/imports/preview", new { })).StatusCode);
        using var client = await host.SignIn();
        foreach (var path in new[] { "../card", "/", "a\\b", "folder//file", "C:/Windows", "." })
        {
            var response = await client.PostAsJsonAsync("/api/imports/preview", new { sourceId = "ftp", path });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.DoesNotContain(host.Home, await response.Content.ReadAsStringAsync());
        }
        var denied = await client.PostAsJsonAsync("/api/imports/preview", new { sourceId = "card", mode = "Move" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        var missingToken = await client.PostAsJsonAsync("/api/imports/preview", new { sourceId = "card" });
        Assert.Equal(HttpStatusCode.Forbidden, missingToken.StatusCode);
    }

    [Fact]
    public async Task Preview_is_read_only_and_resolves_collisions_within_a_plan()
    {
        await using var host = new LibraryHost();
        host.Overrides["StableSeconds"] = "60";
        await using var stub = host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IMediaReader>(new FixedReader()))));
        var folder = Directory.CreateDirectory(Path.Combine(host.Inbox, "Новый год")).FullName;
        TestFiles.Write(folder, "A.JPG", [1, 2]);
        TestFiles.Write(folder, "B.JPG", [1, 2]);
        TestFiles.Write(folder, "A.ARW", [3, 4]);
        var child = Directory.CreateDirectory(Path.Combine(folder, "другая")).FullName;
        TestFiles.Write(child, "a.jpg", [5, 6]);
        TestFiles.Write(child, "a.arw", [7, 8]);
        TestFiles.Write(child, ".sftpgo-upload.A.JPG", [1]);
        TestFiles.Write(child, "empty.jpg", []);
        TestFiles.Write(child, "invalid.txt", [0]);
        TestFiles.Write(child, "pending.jpg", [1], fresh: true);
        using var client = await host.SignInOn(stub);
        var folders = await client.GetFromJsonAsync<FolderResponse>("/api/sources/ftp/folders");
        Assert.Equal("Новый год", Assert.Single(folders!.Folders));
        var response = await client.PostAsJsonAsync("/api/imports/preview", new
        {
            sourceId = "ftp",
            path = "Новый год",
            mode = "Copy"
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(host.Home, body);
        Assert.DoesNotContain("hash", body, StringComparison.OrdinalIgnoreCase);
        var items = JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(9, items.Length);
        Assert.Single(items, item => item.GetProperty("action").GetString() == "Duplicate");
        var renamed = items.Where(i => i.GetProperty("action").GetString() == "Rename").ToList();
        Assert.Equal(2, renamed.Count);
        Assert.Single(renamed.Select(i => Path.GetFileNameWithoutExtension(i.GetProperty("destination").GetString())).Distinct());
        Assert.Contains("Originals/2024/2024-12-29/A.JPG", body);
        Assert.All(new[] { "temporary", "unstable", "unsupported", "empty" }, code => Assert.Contains(code, body));
        Assert.False(Directory.Exists(host.Archive));
        Assert.Equal(9, Directory.EnumerateFiles(host.Inbox, "*", SearchOption.AllDirectories).Count());
    }
}

internal sealed class FixedReader : IMediaReader
{
    public Task<MediaFacts> ReadAsync(string path, MediaKind kind, Stream input, CancellationToken ct) =>
        Task.FromResult(new MediaFacts("2024-12-29T00:01:02.103", "+03:00", "Exif", "Test"));
}

internal static class TestFiles
{
    internal static void Write(string folder, string name, byte[] bytes, bool fresh = false)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        if (!fresh) File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-2));
    }
}
