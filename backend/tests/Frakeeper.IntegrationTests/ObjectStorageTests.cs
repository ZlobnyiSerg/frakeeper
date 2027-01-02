using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.IntegrationTests;

public sealed class ObjectStorageTests
{
    // Tests have their own prefix and only run on a disposable, loopback S3 server.
    private sealed class ObjectStorageFact : FactAttribute
    {
        public ObjectStorageFact()
        {
            if (Environment.GetEnvironmentVariable("FRAKEEPER_S3_TEST_ENDPOINT") == null)
                Skip = "Start the isolated S3 test container and set FRAKEEPER_S3_TEST_ENDPOINT.";
        }
    }

    private static AmazonS3Client Configure(LibraryHost host)
    {
        static string Read(string key) => Environment.GetEnvironmentVariable("FRAKEEPER_S3_TEST_" + key)
            ?? throw new InvalidOperationException("Set test-only S3 credentials.");
        var endpoint = new Uri(Read("ENDPOINT"));
        Assert.Equal("127.0.0.1", endpoint.Host);
        host.Overrides["S3:Endpoint"] = endpoint.GetLeftPart(UriPartial.Authority);
        host.Overrides["S3:Region"] = "us-east-1";
        host.Overrides["S3:Bucket"] = "frakeeper-test";
        host.Overrides["S3:Prefix"] = $"test-{Guid.NewGuid():N}";
        host.Overrides["S3:AccessKey"] = Read("ACCESS_KEY");
        host.Overrides["S3:SecretKey"] = Read("SECRET_KEY");
        return new AmazonS3Client(new BasicAWSCredentials(Read("ACCESS_KEY"), Read("SECRET_KEY")),
            new AmazonS3Config { ServiceURL = endpoint.AbsoluteUri, AuthenticationRegion = "us-east-1", ForcePathStyle = true });
    }

    [ObjectStorageFact]
    public async Task Remote_copy_reopens_without_source_or_local_original_and_can_rebuild_previews()
    {
        await using var host = new LibraryHost { MoveEnabled = true, ReplicaEnabled = true };
        Directory.CreateDirectory(host.Backup);
        using var s3 = Configure(host);
        using var image = NetVips.Image.Black(100, 75);
        var bytes = image.JpegsaveBuffer();
        TestFiles.Write(host.Inbox, "sample.JPG", bytes);
        long asset;
        await using (var app = host.WithWebHostBuilder(_ => { }))
        {
            using var owner = await host.SignInOn(app);
            using var denied = await owner.PostAsJsonAsync("/api/imports/preview", new { sourceId = "ftp", mode = "Move" });
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal(1, (await owner.Import()).GetProperty("added").GetInt32());
            await app.IdleAsync();
            Assert.Equal(0, (await owner.Import()).GetProperty("added").GetInt32());
            Assert.False(Directory.Exists(host.Archive));
            Assert.Equal(Controls.Digests(host.Inbox), Controls.Digests(host.Backup));
            await using var db = app.OpenDatabase();
            var location = await db.Locations.SingleAsync();
            Assert.NotNull(location.ObjectStoreId);
            asset = (await db.Assets.SingleAsync()).Id;
            var objects = await s3.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = "frakeeper-test", Prefix = host.Overrides["S3:Prefix"] + "/"
            });
            var key = Assert.Single(objects.S3Objects).Key;
            Assert.DoesNotContain("sample", key);
            using var remote = await s3.GetObjectAsync("frakeeper-test", key);
            Assert.Equal(SHA256.HashData(bytes), await SHA256.HashDataAsync(remote.ResponseStream));
        }
        Directory.Move(host.Inbox, Path.Combine(host.Home, "offline"));
        Directory.Delete(Path.Combine(host.Home, "cache"), true);
        using var client = await host.SignIn();
        Assert.Equal(bytes, await client.GetByteArrayAsync($"/api/media/{asset}/original"));
        Assert.NotEmpty(await client.GetByteArrayAsync($"/api/media/{asset}/preview"));
        await host.IdleAsync();
        Assert.False(Directory.Exists(host.Archive));
    }

    [ObjectStorageFact]
    public async Task Remote_names_are_reserved_in_the_plan_even_without_a_local_original()
    {
        await using var host = new LibraryHost();
        using var s3 = Configure(host);
        TestFiles.Write(host.Inbox, "same.xmp", "<first/>"u8.ToArray());
        TestFiles.Write(host.Card, "SAME.XMP", "<second/>"u8.ToArray());
        using var owner = await host.SignIn();
        await owner.Import();
        var plan = await owner.Post("imports/preview", new { sourceId = "card", mode = "Copy" });
        var entry = plan.GetProperty("items")[0];
        Assert.Equal("Rename", entry.GetProperty("action").GetString());
        var id = await owner.Submit(plan.GetProperty("token").GetGuid());
        await owner.Complete(id);
        await using var db = host.OpenDatabase();
        Assert.Equal(2, await db.Locations.CountAsync());
        Assert.Equal(entry.GetProperty("destination").GetString(), (await db.Locations.OrderBy(l => l.Id).LastAsync()).Path);
        Assert.False(Directory.Exists(host.Archive));
    }

    [ObjectStorageFact]
    public async Task Multipart_copy_preserves_every_byte_and_supports_ranges()
    {
        await using var host = new LibraryHost();
        using var s3 = Configure(host);
        const int length = 65 * 1024 * 1024 + 19;
        // Large synthetic JPEG with padding before EOI. Only the original stream matters here.
        using var image = NetVips.Image.Black(80, 60);
        var source = Path.Combine(host.Card, "large.JPG");
        await using (var output = File.Create(source))
        {
            await output.WriteAsync(image.JpegsaveBuffer());
            output.Position = length - 4;
            await output.WriteAsync(new byte[] { 23, 42, 255, 217 });
        }
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(-3));
        using var owner = await host.SignIn();
        Assert.Equal(1, (await owner.Import("card")).GetProperty("added").GetInt32());
        await host.IdleAsync();
        var item = (await owner.Get("captures")).GetProperty("items")[0];
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/media/{item.GetProperty("assetId").GetInt64()}/original");
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(length - 4, length - 1);
        using var response = await owner.SendAsync(request);
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(new byte[] { 23, 42, 255, 217 }, await response.Content.ReadAsByteArrayAsync());
        Assert.Empty(Directory.GetFiles(Path.Combine(host.Home, "cache", "transfers")));
        Assert.False(Directory.Exists(host.Archive));
    }

    [ObjectStorageFact]
    public async Task A_conflicting_object_is_never_overwritten_or_committed()
    {
        await using var host = new LibraryHost();
        using var s3 = Configure(host);
        byte[] source = "<x/>"u8.ToArray();
        TestFiles.Write(host.Inbox, "item.xmp", source);
        var digest = Convert.ToHexStringLower(SHA256.HashData(source));
        var key = $"{host.Overrides["S3:Prefix"]}/originals/{digest[..2]}/{digest}";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = "frakeeper-test", Key = key, ContentBody = "<y/>", UseChunkEncoding = false
        });
        using var owner = await host.SignIn();
        var failed = await owner.Import(success: false);
        Assert.Equal("damaged", failed.GetProperty("issues")[0].GetProperty("code").GetString());
        using var remote = await s3.GetObjectAsync("frakeeper-test", key);
        using var reader = new StreamReader(remote.ResponseStream);
        Assert.Equal("<y/>", await reader.ReadToEndAsync());
        Assert.Equal(0, (await owner.Get("stats")).GetProperty("files").GetInt32());
        Assert.Equal(source, await File.ReadAllBytesAsync(Path.Combine(host.Inbox, "item.xmp")));
    }

    [ObjectStorageFact]
    public async Task An_unavailable_bucket_fails_without_local_fallback_and_retries_only_on_the_original_store()
    {
        await using var host = new LibraryHost();
        using var s3 = Configure(host);
        TestFiles.Write(host.Inbox, "doc.xmp", "<x/>"u8.ToArray());
        var before = Controls.Digests(host.Inbox);
        var endpoint = host.Overrides["S3:Endpoint"];
        host.Overrides["S3:Endpoint"] = "http://127.0.0.1:1";
        long id;
        await using (var app = host.WithWebHostBuilder(_ => { }))
        {
            using var owner = await host.SignInOn(app);
            var batch = await owner.Import(success: false);
            id = batch.GetProperty("id").GetInt64();
            Assert.Equal("objectStoreOffline", batch.GetProperty("issues")[0].GetProperty("code").GetString());
            await using var db = app.OpenDatabase();
            Assert.Empty(await db.Files.ToListAsync());
        }
        host.Overrides["S3:Endpoint"] = endpoint;
        using var client = await host.SignIn();
        await client.Post($"imports/{id}/retry", new { });
        var retry = await client.Complete(id, false);
        Assert.Equal("objectStoreChanged", retry.GetProperty("issues")[0].GetProperty("code").GetString());
        Assert.False(Directory.Exists(host.Archive));
        Assert.Equal(before, Controls.Digests(host.Inbox));
    }
}
