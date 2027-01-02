using Frakeeper.Domain.Layout;

namespace Frakeeper.UnitTests;

public sealed class LayoutTests
{
    [Theory]
    [InlineData("FRAME.HIF")]
    [InlineData("FRAME.heif")]
    [InlineData("FRAME.HeIc")]
    public void Heif_stills_share_their_family_with_raw_and_sidecars(string name)
    {
        Assert.Equal("Heif", ArchiveLayout.Identify(name)?.ToString());
        Assert.Equal("FRAME", ArchiveLayout.Family(name + ".xmp"));
    }

    [Theory]
    [InlineData("2024:02:29 00:01:00", "093", "2024-02-29T00:01:00.093")]
    [InlineData("2023:02:29 00:00:00", "", null)]
    [InlineData("2019:08:12 17:18:56", null, "2019-08-12T17:18:56")]
    public void Local_timestamp_preserves_the_camera_day(string stamp, string? sub, string? expected)
    {
        Assert.Equal(expected, MediaFacts.LocalTime(stamp, sub));
        Assert.Equal("+03:00", MediaFacts.ValidOffset("+03:00"));
        Assert.Null(MediaFacts.ValidOffset("-15:00"));
    }

    [Fact]
    public void File_names_are_portable_and_compare_in_normal_form()
    {
        Assert.Equal("Originals/_undated/_NUL", ArchiveLayout.Base("NUL.JPG", null));
        Assert.Equal("Originals/_undated/Фото", ArchiveLayout.Base("Фото.ARW.xmp", null));
        Assert.Equal(ArchiveLayout.Key("É.JPG"), ArchiveLayout.Key("e\u0301.jpg"));
        Assert.False(MediaFacts.Compatible(new(CameraKey: "a"), new(CameraKey: "b")));
        Assert.False(MediaFacts.Compatible(new("2020-05-04T00:00:01.12"), new("2020-05-04T00:00:01.13")));
    }
}
