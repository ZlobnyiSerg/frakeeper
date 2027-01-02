using System.Text.Json;

namespace Frakeeper.IntegrationTests;

public sealed class HeifTests
{
    // Solid blue 64x48 test image encoded with sips, stripped of EXIF with ExifTool.
    private static byte[] Still() => Convert.FromBase64String("""
        AAAAJGZ0eXBoZWljAAAAAG1pZjFNaVBybWlhZk1pSEJoZWljAAABhm1ldGEAAAAAAAAAIWhkbHIAAAAAAAAAAHBpY3QA
        AAAAAAAAAAAAAAAAAAAAJGRpbmYAAAAcZHJlZgAAAAAAAAABAAAADHVybCAAAAABAAAADnBpdG0AAAAAAAEAAAAjaWlu
        ZgAAAAAAAQAAABVpbmZlAgAAAAABAABodmMxAAAAAOZpcHJwAAAAxWlwY28AAAATY29scm5jbHgAAgACAAaAAAAADGNs
        bGkAywBAAAAAFGlzcGUAAAAAAAAAQAAAADAAAAAJaXJvdAAAAAAQcGl4aQAAAAADCAgIAAAAcWh2Y0MBA3AAAACwAAAA
        AAAe8AD8/fj4AAALA6AAAQAXQAEMAf//A3AAAAMAsAAAAwAAAwAecCShAAEAI0IBAQNwAAADALAAAAMAAAMAHqAUIEHB
        jE4h7kWVTcCAgYAgogABAAlEAcBhcshEU2QAAAAZaXBtYQAAAAAAAAABAAEGgQIDBYaEAAAAHmlsb2MAAAAARAAAAQAB
        AAAAAQAAAboAAAAwAAAAAW1kYXQAAAAAAAAAQAAAACwoAa+i+kaBfP/+eEXr/vzv//LHz7Da0T7EHj/8tUm/nST+n/0+
        bgcJmptUfg==
        """);

    [Fact]
    public async Task Only_complete_heif_stills_are_accepted_and_copied_byte_for_byte()
    {
        await using var host = new LibraryHost();
        var image = Still();
        TestFiles.Write(host.Card, "TEST.HIF", image);
        TestFiles.Write(host.Card, "TEST.HIF.xmp", "<x/>"u8.ToArray());
        TestFiles.Write(host.Card, "partial.hif", image[..^1]);
        var movie = Still();
        "isom"u8.CopyTo(movie.AsSpan(8));
        TestFiles.Write(host.Card, "movie.hif", movie);
        var before = Controls.Digests(host.Card);
        using var owner = await host.SignIn();
        var result = await owner.Import("card");
        Assert.Equal(2, result.GetProperty("added").GetInt32());
        var issues = result.GetProperty("issues").EnumerateArray().Select(i => i.GetProperty("code").GetString()).Order();
        Assert.Equal(["invalidMedia", "unstable"], issues);
        var shot = Assert.Single((await owner.Get("captures")).GetProperty("items").EnumerateArray());
        Assert.Equal(["Heif", "Xmp"], shot.GetProperty("kinds").EnumerateArray().Select(k => k.GetString()).Order());
        Assert.Equal(image, await owner.GetByteArrayAsync($"/api/media/{shot.GetProperty("assetId").GetInt64()}/original"));
        Assert.Equal(0, (await owner.Import("card")).GetProperty("added").GetInt32());
        Assert.Equal(before, Controls.Digests(host.Card));
        Assert.Equal(2, Controls.Digests(host.Archive).Length);
    }

    [BenchFact]
    public async Task Heif_metadata_and_preview_use_the_complete_still()
    {
        await using var host = new LibraryHost();
        TestFiles.Write(host.Card, "TEST.HIF", Still());
        using var owner = await host.SignIn();
        await owner.Import("card");
        await host.IdleAsync();
        var shot = Assert.Single((await owner.Get("captures")).GetProperty("items").EnumerateArray());
        var file = (await owner.Get("captures/" + shot.GetProperty("id").GetInt64())).GetProperty("assets")[0];
        Assert.Equal(64, file.GetProperty("width").GetInt32());
        Assert.Equal(48, file.GetProperty("height").GetInt32());
        Assert.True(file.GetProperty("hasPreview").GetBoolean());
        using var preview = NetVips.Image.NewFromBuffer(await owner.GetByteArrayAsync(
            $"/api/media/{file.GetProperty("id").GetInt64()}/preview"));
        Assert.Equal((64, 48), (preview.Width, preview.Height));
    }
}
