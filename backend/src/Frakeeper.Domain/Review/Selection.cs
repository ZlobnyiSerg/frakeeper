using Frakeeper.Domain.Layout;

namespace Frakeeper.Domain.Review;

public sealed record Frame(long Id, long Ticks, MediaFacts Facts, Metrics Quality, string Name);
public sealed record Series(GroupKind Kind, Frame[] Frames, long? SuggestedId);
public sealed record Advice(Verdict Verdict, string[] Reasons);

public static class Selection
{
    public static bool SameCamera(Frame a, Frame b) =>
        a.Facts.Camera == b.Facts.Camera &&
        (a.Facts.CameraKey == null || b.Facts.CameraKey == null || a.Facts.CameraKey == b.Facts.CameraKey);

    public static bool IsVariant(Frame a, Frame b)
    {
        if (Quality.Distance(a.Quality.Fingerprint, b.Quality.Fingerprint) > 6) return false;
        if (a.Ticks != 0 && a.Ticks == b.Ticks && SameCamera(a, b)) return true;
        var stem = ArchiveLayout.Key(ArchiveLayout.Family(a.Name));
        var other = ArchiveLayout.Key(ArchiveLayout.Family(b.Name));
        return stem.Length >= 4 && other.Length >= 4 && (other.StartsWith(stem + "-", StringComparison.Ordinal)
            || stem.StartsWith(other + "-", StringComparison.Ordinal));
    }

    // Only nearby frames from one camera, with similarity to the first and previous frames, can form a burst.
    public static IEnumerable<Series> Find(IEnumerable<Frame> ordered, double gapSeconds)
    {
        var frames = new List<Frame>();
        foreach (var frame in ordered)
        {
            if (frame.Ticks == 0) continue;
            if (frames.Count > 0)
            {
                var last = frames[^1];
                var gap = (frame.Ticks - last.Ticks) / (double)TimeSpan.TicksPerSecond;
                if (gap > gapSeconds || !SameCamera(frame, frames[0]) ||
                    Quality.Distance(frame.Quality.Fingerprint, last.Quality.Fingerprint) > 14 ||
                    Quality.Distance(frame.Quality.Fingerprint, frames[0].Quality.Fingerprint) > 18 ||
                    frames.Count >= 100 || IsVariant(last, frame))
                {
                    if (frames.Count > 1) yield return Rank(frames);
                    frames.Clear();
                }
            }
            frames.Add(frame);
        }
        if (frames.Count > 1) yield return Rank(frames);
    }

    public static Series Rank(IReadOnlyList<Frame> frames)
    {
        var kind = Kind(frames);
        var winner = frames.OrderByDescending(f => f.Quality.Score).ThenByDescending(f => f.Quality.Sharpness)
            .ThenBy(f => f.Id).First();
        return new Series(kind, frames.ToArray(), kind == GroupKind.Burst ? winner.Id : null);
    }

    private static GroupKind Kind(IReadOnlyList<Frame> frames)
    {
        var exposure = new List<double>();
        var bias = new List<double>();
        foreach (var f in frames.Select(f => f.Facts))
        {
            if (f.Bias is double delta) bias.Add(delta);
            if (f.Shutter is > 0 && f.Aperture is > 0 && f.Iso is > 0)
                exposure.Add(Math.Log2(f.Aperture.Value * f.Aperture.Value / f.Shutter.Value * 100 / f.Iso.Value));
        }
        if (exposure.Count == frames.Count && frames.Count >= 3)
        {
            exposure.Sort();
            var steps = exposure.Zip(exposure.Skip(1), (a, b) => b - a).ToArray();
            if (steps.Min() >= .45 && exposure[^1] - exposure[0] >= .95 && steps.Max() - steps.Min() < .35)
                return GroupKind.Bracket;
        }
        if ((bias.Count > 1 && bias.Max() - bias.Min() >= .5) ||
            (exposure.Count > 1 && exposure.Max() - exposure.Min() >= 1))
            return GroupKind.Uncertain;
        return GroupKind.Burst;
    }

    public static Advice Recommend(Frame frame, Series? series)
    {
        if (series?.Kind is GroupKind.Bracket) return new(Verdict.Review, ["bracket"]);
        if (series?.Kind is GroupKind.Uncertain) return new(Verdict.Review, ["uncertain"]);
        // Only a nearly blank, clipped shot is a confident automatic reject. Removal is never implied.
        if (frame.Quality.Sharpness < 8 && frame.Quality.Clipping >= 99)
            return new(Verdict.Reject, ["clipped", "soft"]);
        var signals = new List<string>();
        if (frame.Quality.Sharpness < 35) signals.Add("soft");
        if (frame.Quality.Clipping >= 12) signals.Add("clipped");
        if (series == null)
            return signals.Count == 0 ? new(Verdict.Pick, ["wellExposed"]) : new(Verdict.Review, signals.ToArray());

        var top = series.Frames.Max(f => f.Quality.Score);
        var close = series.Frames.Count(f => top - f.Quality.Score <= 4) > 1;
        if (series.SuggestedId == frame.Id)
        {
            if (frame.Quality.Sharpness == series.Frames.Max(f => f.Quality.Sharpness)) signals.Add("sharpest");
            else signals.Add("best");
            if (close) signals.Add("close");
            var uncertain = close || signals.Contains("soft") || signals.Contains("clipped");
            return new(uncertain ? Verdict.Review : Verdict.Highlight, signals.ToArray());
        }
        if (top - frame.Quality.Score <= 4) return new(Verdict.Review, ["close"]);
        signals.Add("alternate");
        return new(Verdict.Alternative, signals.ToArray());
    }
}
