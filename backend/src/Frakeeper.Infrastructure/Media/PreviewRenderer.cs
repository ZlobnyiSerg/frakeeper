using Frakeeper.Application;
using Frakeeper.Application.Review;
using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;
using Frakeeper.Infrastructure.Data;
using Frakeeper.Infrastructure.Storage;
using NetVips;

namespace Frakeeper.Infrastructure.Media;

internal interface IPreviewRenderer
{
    Task<Metrics?> RenderAsync(StoredFile file, string original, string target, CancellationToken ct);
}

internal sealed class PreviewRenderer(StorageLayout storage, IPhotoAnalyzer analyzer) : IPreviewRenderer
{
    // Bump when orientation, preview settings, measurements or feature extraction change.
    internal const int Revision = 2;

    public async Task<Metrics?> RenderAsync(StoredFile file, string original, string target, CancellationToken ct)
    {
        const int maxJpeg = 128 * 1024 * 1024;
        if (file.Kind == MediaKind.Jpeg && file.Bytes > maxJpeg) throw new LibraryError("mediaLimit");
        var bytes = file.Kind switch
        {
            MediaKind.Jpeg => await File.ReadAllBytesAsync(original, ct),
            MediaKind.Heif => await HeifAsync(file, original, ct),
            MediaKind.Raw => await EmbeddedAsync(original, ct),
            MediaKind.Video => await PosterAsync(original, ct),
            _ => throw new LibraryError("unsupported")
        };
        if (bytes.Length < 4 || bytes[0] != 255 || bytes[1] != 216) throw new LibraryError("previewUnavailable");
        NetVips.NetVips.Concurrency = 2;
        NetVips.Cache.Max = 0;
        using var reduced = Image.ThumbnailBuffer(bytes, 1920, height: 1920, size: Enums.Size.Down,
            noRotate: true, failOn: Enums.FailOn.Error);
        // Rotation can request scanlines in reverse order. Materialize the bounded preview before
        // applying EXIF, so both consumers see identical pixels even with sequential JPEG decoders.
        using var pixels = reduced.CopyMemory();
        using var oriented = Orient(pixels, file.Kind is MediaKind.Video or MediaKind.Heif ? 1 : file.Facts.Orientation);
        var jpeg = oriented.JpegsaveBuffer(q: 86, keep: Enums.ForeignKeep.None);
        var partial = target + ".partial";
        StorageLayout.CheckEntry(partial);
        if (File.Exists(partial)) File.Delete(partial);
        await using (var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            await stream.WriteAsync(jpeg, ct);
        File.Move(partial, target, true);
        if (file.Kind == MediaKind.Video || oriented.Width < 32 || oriented.Height < 32) return null;
        using var sampled = oriented.ThumbnailImage(1024, height: 1024, size: Enums.Size.Down);
        using var luminance = sampled.Colourspace(Enums.Interpretation.Bw);
        using var channel = luminance.ExtractBand(0);
        using var gray = channel.Cast(Enums.BandFormat.Uchar);
        if (gray.Width < 32 || gray.Height < 32) return null;
        return analyzer.Evaluate(gray.WriteToMemory<byte>(), gray.Width, gray.Height);
    }

    private static Image Orient(Image source, int orientation)
    {
        if (orientation is 5 or 7)
        {
            using var flipped = source.Flip(Enums.Direction.Horizontal);
            return flipped.Rot(orientation == 5 ? Enums.Angle.D270 : Enums.Angle.D90);
        }
        return orientation switch
        {
            2 => source.Flip(Enums.Direction.Horizontal),
            3 => source.Rot(Enums.Angle.D180),
            4 => source.Flip(Enums.Direction.Vertical),
            6 => source.Rot(Enums.Angle.D90),
            8 => source.Rot(Enums.Angle.D270),
            _ => source.Copy()
        };
    }

    private async Task<byte[]> EmbeddedAsync(string original, CancellationToken ct)
    {
        foreach (var tag in new[] { "-PreviewImage", "-JpgFromRaw", "-ThumbnailImage" })
        {
            var bytes = await MediaProcess.RunAsync(storage.Options.ExifTool,
                ["-config", "", "-b", tag, "--", original], ct, 64 * 1024 * 1024);
            if (bytes.Length > 0) return bytes;
        }
        throw new LibraryError("previewUnavailable");
    }

    private async Task<byte[]> HeifAsync(StoredFile file, string original, CancellationToken ct)
    {
        // FFmpeg assembles Sony's image grid and applies its rotation. A separate scale filter
        // conflicts with the grid filter, so let libvips reduce the assembled JPEG.
        if (file.Facts.Width is int w && file.Facts.Height is int h && (long)w * h > 128_000_000)
            throw new LibraryError("mediaLimit");
        bool FullFrame(Image image) => file.Facts.Width is not int width || file.Facts.Height is not int height ||
            (image.Width, image.Height) == (width, height) || (image.Width, image.Height) == (height, width);
        try
        {
            var bytes = await MediaProcess.RunAsync(storage.Options.Ffmpeg,
                ["-nostdin", "-v", "error", "-protocol_whitelist", "file,pipe", "-threads", "2",
                 "-filter_complex_threads", "2", "-f", "mov", "-i", original, "-frames:v", "1",
                 "-an", "-c:v", "mjpeg", "-threads", "1", "-q:v", "3", "-f", "image2pipe", "pipe:1"], ct, 64 * 1024 * 1024);
            using var image = Image.NewFromBuffer(bytes);
            if (FullFrame(image)) return bytes;
        }
        catch (LibraryError ex) when (ex.Code is "invalidMedia" or "toolUnavailable") { }
        // Ubuntu 24.04's FFmpeg may reject a still or return just one tile.
        // libheif applies the container transform when decoding the primary image.
        ct.ThrowIfCancellationRequested();
        using var primary = Image.Heifload(original, access: Enums.Access.Sequential, failOn: Enums.FailOn.Error);
        if (!FullFrame(primary)) throw new LibraryError("previewUnavailable");
        using var reduced = primary.ThumbnailImage(1920, height: 1920, size: Enums.Size.Down);
        return reduced.JpegsaveBuffer(q: 92, keep: Enums.ForeignKeep.None);
    }

    private Task<byte[]> PosterAsync(string original, CancellationToken ct) =>
        MediaProcess.RunAsync(storage.Options.Ffmpeg,
            ["-nostdin", "-v", "error", "-protocol_whitelist", "file,pipe", "-threads", "2",
             "-f", "mov", "-i", original, "-frames:v", "1", "-vf", "scale=1280:1280:force_original_aspect_ratio=decrease",
             "-an", "-c:v", "mjpeg", "-threads", "1", "-q:v", "3", "-f", "image2pipe", "pipe:1"], ct, 16 * 1024 * 1024);
}
