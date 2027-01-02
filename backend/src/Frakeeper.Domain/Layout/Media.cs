using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Frakeeper.Domain.Layout;

// Values are persisted as integers in the catalogue. Append new formats.
public enum MediaKind { Jpeg, Raw, Xmp, Video, Heif }
public enum ImportMode { Copy, Index, Move }
public enum PlanAction { New, Duplicate, Rename, Skip }

/// <summary>Camera clock readings are intentionally independent of the server's time zone.</summary>
public sealed record MediaFacts(
    string? Captured = null, string? Offset = null, string? DateSource = null,
    string? Camera = null, string? Lens = null, string? CameraKey = null,
    int? Width = null, int? Height = null, int? Iso = null, double? Aperture = null,
    double? Shutter = null, double? FocalLength = null, double? Bias = null,
    int Orientation = 1, string? Codec = null, double? Duration = null, string? Issue = null)
{
    public static string? LocalTime(string? exif, string? fraction)
    {
        if (!DateTime.TryParseExact(exif?.Trim(), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time)) return null;
        var sub = new string((fraction ?? "").TakeWhile(char.IsAsciiDigit).Take(7).ToArray());
        var stamp = time.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        return sub.Length == 0 ? stamp : stamp + "." + sub;
    }

    public static string? ValidOffset(string? offset) =>
        offset != null && Regex.IsMatch(offset, @"\A[+-](?:(?:0[0-9]|1[0-3]):[0-5][0-9]|14:00)\z") ? offset : null;

    public static bool Compatible(MediaFacts a, MediaFacts b)
    {
        static bool Match(string? first, string? second) =>
            first == null || second == null || string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        return Match(a.CameraKey, b.CameraKey) && Match(a.Camera, b.Camera) && Match(a.Offset, b.Offset)
            && Match(a.Captured?.Split('.')[0], b.Captured?.Split('.')[0])
            && Match(a.Captured?.Split('.').ElementAtOrDefault(1)?.TrimEnd('0'),
                b.Captured?.Split('.').ElementAtOrDefault(1)?.TrimEnd('0'));
    }
}

public static class ArchiveLayout
{
    public static MediaKind? Identify(string name) => Extension(name).ToUpperInvariant() switch
    {
        "JPG" or "JPEG" => MediaKind.Jpeg,
        "HIF" or "HEIF" or "HEIC" => MediaKind.Heif,
        "ARW" => MediaKind.Raw,
        "MP4" => MediaKind.Video,
        "XMP" => MediaKind.Xmp,
        _ => null
    };

    public static string Extension(string name)
    {
        var index = name.LastIndexOf('.');
        return index > 0 ? name[(index + 1)..] : "";
    }

    public static string Stem(string name)
    {
        var index = name.LastIndexOf('.');
        return index > 0 ? name[..index] : name;
    }

    public static string Family(string name)
    {
        var stem = Stem(name);
        return Identify(name) == MediaKind.Xmp && Identify(stem) is MediaKind.Jpeg or MediaKind.Heif or MediaKind.Raw
            ? Stem(stem) : stem;
    }

    public static string Key(string value) => value.Normalize(NormalizationForm.FormC).ToUpperInvariant();

    public static string Base(string name, string? localTime)
    {
        var day = localTime == null ? "_undated" : $"{localTime[..4]}/{localTime[..10]}";
        var stem = Family(name).Normalize(NormalizationForm.FormC);
        stem = string.Concat(stem.Select(c => "<>:\"/\\|?*".Contains(c) || char.IsControl(c) ? '_' : c)).Trim(' ', '.');
        if (stem.Length == 0) stem = "file";
        if (Regex.IsMatch(stem, @"\A(CON|NUL|PRN|AUX|COM[1-9]|LPT[1-9])(\.|\z)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) stem = "_" + stem;
        while (Encoding.UTF8.GetByteCount(stem) > 190) stem = stem[..(char.IsSurrogatePair(stem, stem.Length - 2) ? ^2 : ^1)];
        return $"Originals/{day}/{stem}";
    }
}
