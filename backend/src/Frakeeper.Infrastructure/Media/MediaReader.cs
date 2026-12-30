using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using Frakeeper.Application;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Storage;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Jpeg;

namespace Frakeeper.Infrastructure.Media;

public interface IMediaReader
{
    Task<MediaFacts> ReadAsync(string path, MediaKind kind, Stream input, CancellationToken ct);
}

public sealed class MediaReader(StorageLayout storage) : IMediaReader
{
    public async Task<MediaFacts> ReadAsync(string path, MediaKind kind, Stream input, CancellationToken ct)
    {
        if (kind == MediaKind.Xmp)
        {
            using var xml = XmlReader.Create(input, new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Prohibit,
                MaxCharactersInDocument = 8 * 1024 * 1024,
                XmlResolver = null
            });
            try { while (await xml.ReadAsync()) ct.ThrowIfCancellationRequested(); }
            catch (XmlException) { throw new LibraryError("invalidMedia"); }
            return new();
        }

        var bytes = new byte[12];
        if (await input.ReadAtLeastAsync(bytes, bytes.Length, false, ct) < bytes.Length)
            throw new LibraryError("invalidMedia");
        if (kind == MediaKind.Video)
        {
            if (!bytes.AsSpan(4, 4).SequenceEqual("ftyp"u8)) throw new LibraryError("invalidMedia");
            return await VideoAsync(path, ct);
        }

        if (kind == MediaKind.Jpeg)
        {
            if (bytes[0] != 255 || bytes[1] != 216) throw new LibraryError("invalidMedia");
            var end = new byte[Math.Min(input.Length, 65536)];
            input.Seek(-end.Length, SeekOrigin.End);
            await input.ReadExactlyAsync(end, ct);
            if (end.AsSpan().LastIndexOf(new byte[] { 255, 217 }) < 0) throw new LibraryError("unstable");
        }
        else if (!(bytes.AsSpan(0, 4).SequenceEqual("II*\0"u8) || bytes.AsSpan(0, 4).SequenceEqual("MM\0*"u8)))
            throw new LibraryError("invalidMedia");

        input.Position = 0;
        MediaFacts facts;
        try { facts = Extract(input); }
        catch (Exception ex) when (ex is ImageProcessingException or ArgumentException or FormatException or OverflowException)
        {
            facts = new MediaFacts();
        }
        if (facts.Captured == null || kind == MediaKind.Raw)
        {
            try { facts = await SupplementAsync(path, facts, ct); }
            catch (Exception ex) when (ex is LibraryError or JsonException)
            {
                if (kind == MediaKind.Raw && facts.Captured == null) facts = facts with { Issue = "metadataUnavailable" };
            }
        }
        if (kind == MediaKind.Jpeg && facts.Width is null) throw new LibraryError("invalidMedia");
        return facts;
    }

    private static MediaFacts Extract(Stream stream)
    {
        var entries = ImageMetadataReader.ReadMetadata(stream);
        var ifd = entries.OfType<ExifIfd0Directory>().FirstOrDefault();
        var exif = entries.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var jpeg = entries.OfType<JpegDirectory>().FirstOrDefault();
        var date = MediaFacts.LocalTime(exif?.GetString(0x9003), exif?.GetString(0x9291));

        static int? Number(MetadataExtractor.Directory? dir, int tag) =>
            dir != null && dir.TryGetInt32(tag, out var value) && value > 0 ? value : null;
        double? Rational(int tag) => exif != null && exif.TryGetDouble(tag, out var value) && double.IsFinite(value) ? value : null;
        return new MediaFacts(date, MediaFacts.ValidOffset(exif?.GetString(0x9011)), date != null ? "Exif" : null,
            Clean(ifd?.GetString(0x110)), Clean(exif?.GetString(0xA434)), CameraKey(exif?.GetString(0xA431)),
            Number(jpeg, JpegDirectory.TagImageWidth) ?? Number(exif, 0xA002) ?? Number(ifd, 256),
            Number(jpeg, JpegDirectory.TagImageHeight) ?? Number(exif, 0xA003) ?? Number(ifd, 257),
            Number(exif, 0x8827), Rational(0x829D), Rational(0x829A), Rational(0x920A), Rational(0x9204),
            Number(ifd, 274) ?? 1);
    }

    private static string? Clean(string? field)
    {
        var text = field?.Trim().Trim('\0');
        return string.IsNullOrWhiteSpace(text) || text.Length > 200 ? null : text;
    }

    private static string? CameraKey(string? serial) =>
        Clean(serial) is { } value ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))) : null;

    private static string? Text(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) ? Clean(value.ToString()) : null;

    private static double? Value(JsonElement obj, string key) =>
        double.TryParse(Text(obj, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) &&
        double.IsFinite(n) ? n : null;

    private async Task<MediaFacts> SupplementAsync(string path, MediaFacts facts, CancellationToken ct)
    {
        var bytes = await MediaProcess.RunAsync(storage.Options.ExifTool,
            ["-config", "", "-j", "-n", "-DateTimeOriginal", "-SubSecTimeOriginal", "-OffsetTimeOriginal",
             "-Model", "-LensModel", "-ImageWidth", "-ImageHeight", "-ISO", "-FNumber", "-FocalLength",
             "-ExposureTime", "-ExposureCompensation", "-Orientation", "-SerialNumber", "--", path], ct);
        using var json = JsonDocument.Parse(bytes);
        var row = json.RootElement[0];
        var time = MediaFacts.LocalTime(Text(row, "DateTimeOriginal"), Text(row, "SubSecTimeOriginal"));
        return facts with
        {
            Captured = facts.Captured ?? time,
            DateSource = facts.DateSource ?? (time != null ? "ExifTool" : null),
            Offset = facts.Offset ?? MediaFacts.ValidOffset(Text(row, "OffsetTimeOriginal")),
            Camera = facts.Camera ?? Text(row, "Model"),
            CameraKey = facts.CameraKey ?? CameraKey(Text(row, "SerialNumber")),
            Lens = facts.Lens ?? Text(row, "LensModel"),
            Width = (int?)Value(row, "ImageWidth") ?? facts.Width,
            Height = (int?)Value(row, "ImageHeight") ?? facts.Height,
            Iso = facts.Iso ?? (int?)Value(row, "ISO"),
            Aperture = facts.Aperture ?? Value(row, "FNumber"),
            FocalLength = facts.FocalLength ?? Value(row, "FocalLength"),
            Shutter = facts.Shutter ?? Value(row, "ExposureTime"),
            Bias = facts.Bias ?? Value(row, "ExposureCompensation"),
            Orientation = (int?)Value(row, "Orientation") ?? facts.Orientation
        };
    }

    private async Task<MediaFacts> VideoAsync(string path, CancellationToken ct)
    {
        try
        {
            var bytes = await MediaProcess.RunAsync(storage.Options.Ffprobe,
                ["-v", "error", "-protocol_whitelist", "file,pipe", "-f", "mov", "-select_streams", "v:0",
                 "-show_entries", "stream=codec_name,width,height:format=duration:format_tags=creation_time",
                 "-of", "json", path], ct);
            using var json = JsonDocument.Parse(bytes);
            var format = json.RootElement.GetProperty("format");
            var streams = json.RootElement.GetProperty("streams");
            if (streams.GetArrayLength() == 0) return new(Issue: "codecUnsupported");
            var video = streams[0];
            var codec = Text(video, "codec_name");
            var stamp = format.TryGetProperty("tags", out var tags) ? Text(tags, "creation_time") : null;
            var known = stamp != null && (stamp.EndsWith('Z') || MediaFacts.ValidOffset(stamp.Length >= 6 ? stamp[^6..] : null) != null);
            DateTimeOffset? date = known && DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time) && time.Year > 1904 ? time : null;
            return new MediaFacts(date?.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture),
                date?.ToString("zzz", CultureInfo.InvariantCulture), date != null ? "QuickTime" : null,
                Width: (int?)Value(video, "width"), Height: (int?)Value(video, "height"), Codec: codec,
                Duration: Value(format, "duration"), Issue: codec is "h264" or "av1" or "vp9" ? null : "codecUnsupported");
        }
        catch (LibraryError ex) when (ex.Code == "toolUnavailable") { return new(Issue: "toolUnavailable"); }
        catch (Exception ex) when (ex is LibraryError or JsonException or KeyNotFoundException)
        {
            throw new LibraryError("invalidMedia");
        }
    }
}
