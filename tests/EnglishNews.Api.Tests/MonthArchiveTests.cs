using EnglishNews.Core.Sync;

namespace EnglishNews.Api.Tests;

/// <summary>補抓月份的驗證與月份列表頁的解析（純函式，不經過 API）。</summary>
public sealed class MonthArchiveTests
{
    private static readonly TimeProvider Clock = new FixedClock(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Theory]
    [InlineData("2026-11", 2026, 11)]
    [InlineData("2026-12", 2026, 12)]
    [InlineData(" 2000-01 ", 2000, 1)]
    public void 合法月份(string text, int year, int month)
    {
        Assert.True(MonthArchive.TryParse(text, Clock, out var parsed, out _));
        Assert.Equal(new DateOnly(year, month, 1), parsed);
    }

    [Theory]
    [InlineData("2027-01")]
    [InlineData("2026-13")]
    [InlineData("1999-12")]
    [InlineData("2026-1")]
    [InlineData("")]
    [InlineData(null)]
    public void 不合法或未來的月份(string? text)
    {
        Assert.False(MonthArchive.TryParse(text, Clock, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData(2026, 11, "2611-2702.html")]
    [InlineData(2026, 12, "2611-2702.html")]
    [InlineData(2027, 1, "2611-2702.html")]
    [InlineData(2027, 2, "2611-2702.html")]
    [InlineData(2027, 3, "2703-2706.html")]
    [InlineData(2027, 6, "2703-2706.html")]
    [InlineData(2026, 7, "2607-2610.html")]
    [InlineData(2026, 10, "2607-2610.html")]
    [InlineData(2011, 12, "1111-1202.html")]
    [InlineData(2012, 2, "1111-1202.html")]
    [InlineData(2012, 4, "1203-1206.html")]
    [InlineData(2000, 1, "9911-0002.html")]
    public void 封存區間頁依月份算出_四個月一頁_區間為十一到二_三到六_七到十(int year, int month, string expected)
    {
        Assert.Equal(expected, MonthArchive.PagePath(new DateOnly(year, month, 1)));
    }

    [Fact]
    public void 解析區間頁_只留目標月份_略過難度頁_其他月份_非課程連結與重複連結()
    {
        const string html = """
            <ul>
              <li><a href="2611/261112-sunflower-tram.html"> Sunflower
                tram </a> <a href="2611/261112-sunflower-tram-0.html">Level 0</a> <a href="/2611/261112-sunflower-tram-2.html">2</a></li>
              <li><a href="2611/261119-paper-boat-6.html">Paper boat</a> <a href="2611/261119-paper-boat-6-1.html">1</a></li>
              <li><a href="2611/261119-paper-boat-6.html#top"></a></li>
              <li><a href="2612/261201-elsewhere.html">Other month</a></li>
              <li><a href="2611/261130-late-lesson.html">x</a><a href="2610/261130-mismatch.html">y</a></li>
              <li><a href="https://example.com/2611/261103-promo.html">promo</a></li>
              <li><a href="https://www.breakingnewsenglish.com/2611/261103-absolute-link.html">Absolute</a></li>
              <li><a href="2611-2702.html">self</a> <a href="2607-2610.html">previous range</a></li>
              <li><a href="2701/270105-next-year.html">Same range, other month</a></li>
            </ul>
            """;

        var lessons = MonthArchive.ParseLessons(new DateOnly(2026, 11, 1), html);

        // 依日期新到舊；資料夾與日期不符（2610/261130-…）、其他月份、其他網域的連結都不算
        Assert.Equal(["late-lesson", "paper-boat-6", "sunflower-tram", "absolute-link"], lessons.Select(l => l.Key.Slug));
        Assert.Equal("Sunflower tram", lessons.Single(l => l.Key.Slug == "sunflower-tram").Title);
        Assert.Equal("Paper boat", lessons.Single(l => l.Key.Slug == "paper-boat-6").Title);
        Assert.All(lessons, l => Assert.Equal("2611", l.Key.Folder));
    }
}
