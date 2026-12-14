using EnglishNews.Core.Lessons;

namespace EnglishNews.Api.Tests;

/// <summary>課程網址規則：辨識主課程頁、由難度頁後綴判斷 Easier／Harder 與 Level。</summary>
public sealed class LessonUrlSchemeTests
{
    [Theory]
    [InlineData("https://breakingnewsenglish.com/2612/261210-cloudberry-garden.html", "2026-12-10", "cloudberry-garden")]
    [InlineData("http://www.breakingnewsenglish.com/2611/261119-paper-boat-6.html", "2026-11-19", "paper-boat-6")]
    [InlineData("2611/261123-copper-bells.html", "2026-11-23", "copper-bells")]
    public void 辨識主課程頁的日期與_slug(string url, string date, string slug)
    {
        Assert.True(LessonUrlScheme.TryParseMainPage(url, out var key));
        Assert.Equal(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), key.Date);
        Assert.Equal(slug, key.Slug);
    }

    [Theory]
    [InlineData("http://www.esldiscussions.com")]
    [InlineData("http://www.famouspeoplelessons.com")]
    [InlineData("https://breakingnewsenglish.com/podcast.html")]
    [InlineData("https://example.com/2612/261210-cloudberry-garden.html")]
    [InlineData("https://breakingnewsenglish.com/2611/261210-cloudberry-garden.html")] // 月份資料夾與日期不符
    [InlineData("https://breakingnewsenglish.com/2612/261299-bad-date.html")]
    public void 非課程網址不被當成課程(string url)
    {
        Assert.False(LessonUrlScheme.TryParseMainPage(url, out _));
    }

    [Fact]
    public void 連到_0_1_2_為_Easier_連到_4_5_為_Harder()
    {
        var garden = Key("2612/261210-cloudberry-garden.html");
        Assert.Equal(Difficulty.Easier, LessonUrlScheme.Classify(garden,
            ["261210-cloudberry-garden-0.html", "261210-cloudberry-garden-1.html", "261210-cloudberry-garden-l.html"]));

        var youth = Key("2612/261207-clockwork-fox.html");
        Assert.Equal(Difficulty.Harder, LessonUrlScheme.Classify(youth,
            ["/2612/261207-clockwork-fox-4.html", "261207-clockwork-fox-5.html", "261207-clockwork-fox.pdf"]));

        // 沒有難度連結、或兩種都有：無法判斷
        Assert.Null(LessonUrlScheme.Classify(youth, ["261207-clockwork-fox-l.html"]));
        Assert.Null(LessonUrlScheme.Classify(youth, ["261207-clockwork-fox-1.html", "261207-clockwork-fox-4.html"]));
    }

    [Fact]
    public void Slug_以數字結尾時不會被誤判成難度後綴()
    {
        var gta = Key("2611/261119-paper-boat-6.html");
        Assert.Null(LessonUrlScheme.LevelSuffixOf(gta, "261119-paper-boat-6.html"));
        Assert.Equal(4, LessonUrlScheme.LevelSuffixOf(gta, "261119-paper-boat-6-4.html"));
        Assert.Null(LessonUrlScheme.LevelSuffixOf(gta, "261119-paper-boat-6-3.html")); // Level 3、6 沒有後綴
        Assert.Null(LessonUrlScheme.LevelSuffixOf(gta, "261119-paper-boat-6-dictation-01.html"));
    }

    [Fact]
    public void 無後綴的主課程頁在_Easier_課是_Level_3_在_Harder_課是_Level_6()
    {
        Assert.Equal(3, LessonUrlScheme.LevelOf(Difficulty.Easier, suffix: null));
        Assert.Equal(6, LessonUrlScheme.LevelOf(Difficulty.Harder, suffix: null));
        Assert.Equal(1, LessonUrlScheme.LevelOf(Difficulty.Easier, 1));
        Assert.Equal(5, LessonUrlScheme.LevelOf(Difficulty.Harder, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => LessonUrlScheme.LevelOf(Difficulty.Easier, 4));

        var garden = Key("2612/261210-cloudberry-garden.html");
        Assert.Equal([0, 1, 2, 3], LessonUrlScheme.LevelsOf(Difficulty.Easier));
        Assert.Equal([4, 5, 6], LessonUrlScheme.LevelsOf(Difficulty.Harder));
        Assert.Equal("2612/261210-cloudberry-garden.html", LessonUrlScheme.LevelPagePath(garden, Difficulty.Easier, 3));
        Assert.Equal("2612/261210-cloudberry-garden-0.html", LessonUrlScheme.LevelPagePath(garden, Difficulty.Easier, 0));
        Assert.Equal("2612/261210-cloudberry-garden.html", LessonUrlScheme.LevelPagePath(garden, Difficulty.Harder, 6));
    }

    private static LessonKey Key(string path)
    {
        Assert.True(LessonUrlScheme.TryParseMainPage(path, out var key));
        return key;
    }
}
