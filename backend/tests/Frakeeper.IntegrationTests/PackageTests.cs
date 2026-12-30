using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Frakeeper.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Frakeeper.IntegrationTests;

public sealed class PackageTests
{
    [Fact]
    public async Task Earlier_catalogue_with_linked_files_upgrades_once_and_reopens()
    {
        await using var host = new LibraryHost();
        var state = Directory.CreateDirectory(Path.Combine(host.Home, "state")).FullName;
        var options = new DbContextOptionsBuilder<PhotoDbContext>().UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(state, "catalogue.sqlite"),
            Pooling = false
        }.ToString()).Options;
        await using (var db = new PhotoDbContext(options))
        {
            var initial = db.Database.GetMigrations().First();
            await db.GetService<IMigrator>().MigrateAsync(initial);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO Captures (Id,Name,StemKey,CaptureTicks,Facts,Version) VALUES(1,'A.JPG','A',0,'{{}}',1);
                INSERT INTO Files (Id,Hash,Bytes,OriginalName,Kind,Facts,Replica,HasPreview,AnalysisRevision)
                  VALUES(1,'sample',123,'A.JPG',0,'{{}}',0,0,0);
                INSERT INTO Assets (CaptureId,FileId) VALUES (1,1);
                INSERT INTO Locations (FileId,SourceId,Path,Key,Modified) VALUES (1,'card','A.JPG','A.JPG',42);
                """);
            Assert.Single(await db.Database.GetAppliedMigrationsAsync());
        }
        for (var pass = 0; pass < 2; pass++)
        {
            await using var instance = host.WithWebHostBuilder(_ => { });
            using var owner = await host.SignInOn(instance);
            var shot = await owner.Get("captures/1");
            Assert.Equal("A.JPG", shot.GetProperty("assets")[0].GetProperty("name").GetString());
            var current = shot.GetProperty("capture");
            if (pass == 0) await owner.Put("captures/1/decision", new { version = current.GetProperty("version").GetInt64(), stars = 3 });
            else Assert.Equal(3, current.GetProperty("stars").GetInt32());
            await using var upgraded = instance.OpenDatabase();
            Assert.Single(Directory.GetFiles(Path.Combine(state, "before-upgrade"), "*.sqlite"));
            Assert.Empty(await upgraded.Database.GetPendingMigrationsAsync());
            Assert.Equal(1, await upgraded.Assets.CountAsync());
        }
    }

    [Fact]
    public async Task Anonymous_clients_cannot_negotiate_progress_or_see_a_catalogue()
    {
        await using var host = new LibraryHost();
        using var visitor = host.CreateClient();
        foreach (var route in new[] { "captures", "captures/1", "stats", "albums", "settings", "imports", "media/1/preview" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/" + route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await visitor.PostAsync("/hubs/progress/negotiate?negotiateVersion=1", null)).StatusCode);
        using var owner = await host.SignIn();
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/hubs/progress/negotiate?negotiateVersion=1", null)).StatusCode);
    }

    [BenchFact]
    public async Task Mp4_posters_ranges_and_codec_limits_preserve_both_originals()
    {
        await using var host = new LibraryHost();
        foreach (var encoder in new[] { "libx264", "mpeg4" })
        {
            var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true };
            var path = Path.Combine(host.Inbox, encoder + ".MP4");
            foreach (var arg in new[]
                     {
                         "-v", "error", "-f", "lavfi", "-i", "testsrc2=size=480x320:rate=12", "-t", "1.5",
                         "-an", "-c:v", encoder, "-threads", "1", "-metadata", "creation_time=2025-03-21T11:25:30Z", path
                     }) start.ArgumentList.Add(arg);
            using var proc = Process.Start(start)!;
            await proc.WaitForExitAsync();
            Assert.Equal(0, proc.ExitCode);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-2));
        }
        var before = Controls.Digests(host.Inbox);
        using var client = await host.SignIn();
        await client.Import();
        await host.IdleAsync();
        var shots = (await client.Get("captures")).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, shots.Length);
        foreach (var shot in shots)
        {
            Assert.True(shot.GetProperty("video").GetBoolean());
            Assert.True(shot.GetProperty("hasPreview").GetBoolean());
            Assert.Equal("2025-03-21T11:25:30.000", shot.GetProperty("captured").GetString());
            Assert.Equal("+00:00", shot.GetProperty("offset").GetString());
            var item = await client.Get("captures/" + shot.GetProperty("id").GetInt64());
            var file = item.GetProperty("assets")[0];
            var seconds = file.GetProperty("duration").GetDouble();
            Assert.InRange(seconds, 1.4, 1.6);
            if (shot.GetProperty("name").GetString() == "mpeg4.MP4")
                Assert.Equal("codecUnsupported", file.GetProperty("issue").GetString());
            else Assert.Equal("h264", file.GetProperty("codec").GetString());
            using var get = new HttpRequestMessage(HttpMethod.Get, $"/api/media/{file.GetProperty("id").GetInt64()}/original");
            get.Headers.Range = new RangeHeaderValue(100, 999);
            using var chunk = await client.SendAsync(get);
            Assert.Equal(HttpStatusCode.PartialContent, chunk.StatusCode);
            Assert.Equal(900, (await chunk.Content.ReadAsByteArrayAsync()).Length);
            Assert.Equal("video/mp4", chunk.Content.Headers.ContentType?.MediaType);
        }
        Assert.Equal(before, Controls.Digests(host.Archive));
        Assert.Equal(before, Controls.Digests(host.Inbox));
    }
}
