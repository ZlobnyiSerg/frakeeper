using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Frakeeper.Application.Sources;
using Microsoft.Extensions.DependencyInjection;

namespace Frakeeper.IntegrationTests;

/// <summary>Opt-in tests use the published, non-private manifest. Only the two named fixture folders are copied.</summary>
public sealed class BenchFactAttribute : FactAttribute
{
    public BenchFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FRAKEEPER_BENCH")))
            Skip = "Generate the public controls and set FRAKEEPER_BENCH to their parent folder.";
    }
}

internal static class Controls
{
    public static string Root => Environment.GetEnvironmentVariable("FRAKEEPER_BENCH")!;

    public static void Copy(string subfolder, string destination)
    {
        var path = Path.Combine(Root, subfolder);
        foreach (var src in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            var output = Path.Combine(destination, Path.GetRelativePath(path, src));
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.Copy(src, output);
            File.SetLastWriteTimeUtc(output, DateTime.UtcNow.AddMinutes(-2));
        }
    }

    public static string[] Digests(string path) => Directory.GetFiles(path, "*", SearchOption.AllDirectories)
        .Select(file =>
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(stream));
        }).Order(StringComparer.Ordinal).ToArray();
}

public sealed class BenchPreviewTests
{
    [BenchFact]
    public async Task Control_files_keep_their_camera_days_and_source_bytes()
    {
        await using var host = new LibraryHost();
        Controls.Copy("controls", host.Inbox);
        Controls.Copy("sequences", Path.Combine(host.Inbox, "sequences"));
        var before = Controls.Digests(host.Inbox);
        Assert.Equal(29, before.Length);
        using var client = await host.SignIn();
        using var response = await client.PostAsJsonAsync("/api/imports/preview", new { sourceId = "ftp", path = "", mode = "Copy" });
        response.EnsureSuccessStatusCode();
        var plan = await response.Content.ReadFromJsonAsync<JsonElement>();
        var rows = plan.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(29, rows.Length);
        Assert.Empty(rows.Where(x => x.GetProperty("action").GetString() == "Skip").Select(x => x.GetProperty("reason").GetString()));
        Assert.Equal(2, rows.Count(x => x.GetProperty("action").GetString() == "Duplicate"));
        JsonElement Find(string file) => rows.Single(x => x.GetProperty("path").GetString() == file);
        var chart = Find("focus/CHART12.JPG");
        Assert.Equal("+03:00", chart.GetProperty("offset").GetString());
        Assert.StartsWith("2023-08-12T00:01:00.", chart.GetProperty("captured").GetString());
        Assert.Equal("Originals/2023/2023-08-12/CHART12.JPG", chart.GetProperty("destination").GetString());
        Assert.Equal("Originals/_undated/NODATE.JPG", Find("edge/NODATE.JPG").GetProperty("destination").GetString());
        var raw = Find("card/PAIR.ARW");
        Assert.Equal("ILCE-7M3", raw.GetProperty("camera").GetString());
        Assert.Equal("+01:00", raw.GetProperty("offset").GetString());
        Assert.Equal("2018-03-13T16:38:13", raw.GetProperty("captured").GetString());
        Assert.Equal("Companion", Find("card/PAIR.XMP").GetProperty("dateSource").GetString());
        Assert.Equal(1, rows.Count(x => x.GetProperty("action").GetString() == "Rename"));
        var registry = host.Services.GetRequiredService<IPlanRegistry>();
        var ladder = registry.Get(plan.GetProperty("token").GetGuid()).Entries.Single(x => x.File.Path == "sequences/LADDER1.JPG").File;
        Assert.Equal(4, ladder.Facts.Aperture);
        Assert.Equal(100, ladder.Facts.Iso);
        Assert.Equal(1.0 / 125, ladder.Facts.Shutter!.Value, 5);
        Assert.Equal(before, Controls.Digests(host.Inbox));
        Assert.False(Directory.Exists(host.Archive));
    }
}
