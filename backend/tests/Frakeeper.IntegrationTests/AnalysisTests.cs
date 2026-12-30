using System.Net;
using System.Net.Http.Headers;
using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;
using Frakeeper.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.IntegrationTests;

public sealed class AnalysisTests
{
    [BenchFact]
    public async Task Quarter_turns_swap_preview_dimensions_without_altering_originals()
    {
        await using var host = new LibraryHost();
        for (var orientation = 1; orientation <= 8; orientation++)
        {
            var path = Path.Combine(host.Inbox, $"TURN-{orientation}.JPG");
            File.Copy(Path.Combine(Controls.Root, "controls", "focus", "CHART12.JPG"), path);
            var tool = new System.Diagnostics.ProcessStartInfo("exiftool") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "-config", "", "-q", "-overwrite_original", $"-Orientation#={orientation}", "--", path })
                tool.ArgumentList.Add(arg);
            using var proc = System.Diagnostics.Process.Start(tool)!;
            await proc.WaitForExitAsync();
            Assert.Equal(0, proc.ExitCode);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-3));
        }
        var original = Controls.Digests(host.Inbox);
        using var owner = await host.SignIn();
        await owner.Import();
        await host.IdleAsync();
        Assert.Equal(original, Controls.Digests(host.Inbox));
        Assert.Equal(original, Controls.Digests(host.Archive));
        await using var db = host.OpenDatabase();
        var assets = await db.Assets.Include(a => a.File).ToListAsync();
        Assert.Equal(8, assets.Count);
        foreach (var asset in assets)
        {
            var rotated = asset.File.Facts.Orientation >= 5;
            using var preview = NetVips.Image.NewFromBuffer(await owner.GetByteArrayAsync($"/api/media/{asset.Id}/preview"));
            Assert.Equal(rotated ? 1080 : 1600, preview.Width);
            Assert.Equal(rotated ? 1600 : 1080, preview.Height);
        }
    }

    [BenchFact]
    public async Task Known_focus_targets_are_recommended_and_brackets_protected()
    {
        await using var host = new LibraryHost();
        Controls.Copy("controls/focus", host.Inbox);
        Controls.Copy("sequences", Path.Combine(host.Inbox, "sequence"));
        Controls.Copy("controls/variant", Path.Combine(host.Inbox, "variant"));
        using var owner = await host.SignIn();
        await owner.Import();
        await host.IdleAsync();
        await using var db = host.OpenDatabase();
        var rows = await db.Captures.Include(c => c.Group).OrderBy(c => c.Name).ToListAsync();
        var expected = new[] { "CHART12.JPG", "CHART21.JPG", "CHART33.JPG" };
        Assert.Equal(18, rows.Count);
        Assert.Equal(18, await db.Analyses.CountAsync());
        Assert.Equal(18, await db.Files.CountAsync(f => f.HasPreview));
        var leaders = rows.Where(c => c.Name.StartsWith("CHART") && c.Id == c.Group?.SuggestedId).Select(c => c.Name);
        Assert.Equal(expected, leaders);
        Assert.All(rows.Where(c => c.Name.StartsWith("LADDER")), c =>
        {
            Assert.Equal(GroupKind.Bracket, c.Group?.Kind);
            Assert.Null(c.Group?.SuggestedId);
            Assert.Equal(Verdict.Review, c.Suggested);
        });
        Assert.All(rows.Where(c => c.Name.StartsWith("FLAT")), c => Assert.Equal(GroupKind.Burst, c.Group?.Kind));
        Assert.True(await db.Variants.CountAsync() >= 2);
    }

    [BenchFact]
    public async Task Raw_preview_uses_embedded_image_and_originals_require_login()
    {
        await using var host = new LibraryHost();
        Controls.Copy("controls/card", host.Card);
        using var client = await host.SignIn();
        await client.Import("card");
        await host.IdleAsync();
        await using var db = host.OpenDatabase();
        var raw = await db.Assets.Include(a => a.File).SingleAsync(a => a.File.Kind == MediaKind.Raw);
        Assert.True(raw.File.HasPreview, raw.File.Issue);
        using var anon = host.CreateClient();
        var media = "/api/media/" + raw.Id;
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(media + "/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(media + "/original")).StatusCode);
        using var first = await client.GetAsync(media + "/preview");
        first.EnsureSuccessStatusCode();
        var bytes = await first.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 10000);
        Assert.Equal("image/jpeg", first.Content.Headers.ContentType?.MediaType);
        Assert.True(first.Headers.CacheControl?.NoStore);
        Assert.True(bytes.AsSpan().IndexOf("Exif\0\0"u8) < 0);
        var cache = Directory.GetFiles(Path.Combine(host.Home, "cache", "previews"), raw.File.Hash + "*.jpg").Single();
        File.Delete(cache);
        using var again = await client.GetAsync(media + "/preview");
        Assert.Equal(bytes, await again.Content.ReadAsByteArrayAsync());
        using var range = new HttpRequestMessage(HttpMethod.Get, media + "/original");
        range.Headers.Range = new RangeHeaderValue(10, 55);
        using var part = await client.SendAsync(range);
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal(46, (await part.Content.ReadAsByteArrayAsync()).Length);
    }
}

internal static class AnalysisWait
{
    internal static async Task IdleAsync(this WebApplicationFactory<Program> host)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        for (; ; )
        {
            await using var db = host.OpenDatabase();
            if (!await db.Jobs.AnyAsync(j => j.State == JobState.Running || j.State == JobState.Waiting))
            {
                var issues = await db.Jobs.Where(j => j.State == JobState.Failed).Select(x => x.Issue).ToArrayAsync();
                Assert.Empty(issues);
                return;
            }
            await Task.Delay(150, timeout.Token);
        }
    }
}
