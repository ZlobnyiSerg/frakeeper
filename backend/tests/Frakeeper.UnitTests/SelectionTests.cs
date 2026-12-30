using Frakeeper.Domain.Layout;
using Frakeeper.Domain.Review;

namespace Frakeeper.UnitTests;

public sealed class SelectionTests
{
    private static Frame FrameAt(int index, string fingerprint, int score = 80, double? bias = null) =>
        new(index, index * TimeSpan.TicksPerMillisecond * 150, new MediaFacts(Camera: "Camera", Bias: bias),
            new Metrics(score, 2, score, fingerprint), $"FRAME{index}.JPG");

    [Fact]
    public void Frames_with_different_views_or_a_large_gap_do_not_form_a_burst()
    {
        var shots = new[] { FrameAt(1, "0000000000000000"), FrameAt(2, "FFFFFFFFFFFFFFFF"), FrameAt(200, "FFFFFFFFFFFFFFFF") };
        Assert.Empty(Selection.Find(shots, 2));
        var b = shots[2] with { Ticks = 3 * TimeSpan.TicksPerMillisecond * 150, Facts = new(Camera: "Other") };
        Assert.Empty(Selection.Find([shots[1], b], 2));
    }

    [Fact]
    public void Close_scores_get_review_and_not_rejection()
    {
        var first = FrameAt(1, "1a23", 80);
        var second = FrameAt(2, "1a23", 78);
        var series = Assert.Single(Selection.Find([first, second], 2));
        Assert.Equal(1, series.SuggestedId);
        Assert.Equal(Verdict.Review, Selection.Recommend(first, series).Verdict);
        Assert.Equal(Verdict.Review, Selection.Recommend(second, series).Verdict);
    }

    [Fact]
    public void Severe_clipping_requires_a_flat_frame_and_never_rejects_a_protected_shot()
    {
        var black = Quality.Measure(new byte[64 * 64], 64, 64);
        var neutral = Quality.Measure(Enumerable.Repeat((byte)125, 64 * 64).ToArray(), 64, 64);
        var blank = FrameAt(1, "0") with { Quality = black };
        Assert.Equal(Verdict.Reject, Selection.Recommend(blank, null).Verdict);
        Assert.Equal(Verdict.Review, Selection.Recommend(blank with { Quality = neutral }, null).Verdict);
        var bracket = new Series(GroupKind.Bracket, [blank], null);
        Assert.Equal(Verdict.Review, Selection.Recommend(blank, bracket).Verdict);
        Assert.Equal(100, black.Clipping);
    }

    [Fact]
    public void A_bias_only_series_stays_on_review()
    {
        var series = Assert.Single(Selection.Find([FrameAt(1, "1", bias: 0), FrameAt(2, "1", bias: -1),
            FrameAt(3, "1", bias: 1)], 2));
        Assert.Equal(GroupKind.Uncertain, series.Kind);
        Assert.Null(series.SuggestedId);
        Assert.All(series.Frames, f => Assert.Equal(Verdict.Review, Selection.Recommend(f, series).Verdict));
    }
}
