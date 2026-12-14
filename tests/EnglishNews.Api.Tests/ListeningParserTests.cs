using EnglishNews.Core.Lessons;
using EnglishNews.Core.Media;
using EnglishNews.Core.Parsing;

namespace EnglishNews.Api.Tests;

/// <summary>聽力頁解析器樣本測試（次要 seam）：輸入仿製結構的虛構的 <c>-l.html</c>，檢查辨識出的音檔種類。</summary>
public sealed class ListeningParserTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612");
    private static readonly LessonKey Garden = new(new DateOnly(2026, 12, 10), "cloudberry-garden");
    private static readonly LessonKey Fox = new(new DateOnly(2026, 12, 7), "clockwork-fox");

    private static string Page(string name) => File.ReadAllText(Path.Combine(Root, name));

    [Theory]
    [InlineData("261210-cloudberry-garden-l.html", "cloudberry-garden", 2026, 12, 10)]
    [InlineData("261207-clockwork-fox-l.html", "clockwork-fox", 2026, 12, 7)]
    public void 聽力頁解析出_5_種語速與北美英國口音(string file, string slug, int year, int month, int day)
    {
        var kinds = ListeningParser.ParseAudioKinds(new LessonKey(new DateOnly(year, month, day), slug), Page(file));

        Assert.Equal(
            [AudioKind.Slowest, AudioKind.Slower, AudioKind.MediumAmerican, AudioKind.MediumBritish, AudioKind.Faster, AudioKind.Fastest],
            kinds);
    }

    [Fact]
    public void 其他課或其他難度的音檔連結不算這一課的音檔()
    {
        const string html = """
            <audio><source src="261210-cloudberry-garden-0ss.mp3"></audio>
            <audio><source src="261207-clockwork-fox.mp3"></audio>
            <audio><source src="261210-cloudberry-garden-01.mp3"></audio>
            <audio><source src="../pages/ogg.ogg"></audio>
            <audio><source src="261210-cloudberry-garden-f.mp3?x=1"></audio>
            """;

        Assert.Equal([AudioKind.Faster], ListeningParser.ParseAudioKinds(Garden, html));
    }

    [Fact]
    public void 沒有任何這一課的音檔時丟出解析例外()
    {
        Assert.Throws<ListeningParseException>(() => ListeningParser.ParseAudioKinds(Fox, Page("261210-cloudberry-garden-l.html")));
    }

    [Theory]
    [InlineData(AudioKind.Slowest, "2612/261210-cloudberry-garden-ss.mp3")]
    [InlineData(AudioKind.Slower, "2612/261210-cloudberry-garden-s.mp3")]
    [InlineData(AudioKind.MediumAmerican, "2612/261210-cloudberry-garden-a.mp3")]
    [InlineData(AudioKind.MediumBritish, "2612/261210-cloudberry-garden.mp3")]
    [InlineData(AudioKind.Faster, "2612/261210-cloudberry-garden-f.mp3")]
    [InlineData(AudioKind.Fastest, "2612/261210-cloudberry-garden-ff.mp3")]
    public void 音檔網址規則與辨識互為反向(AudioKind kind, string path)
    {
        Assert.Equal(path, LessonUrlScheme.AudioPath(Garden, kind));
        Assert.Equal(kind, LessonUrlScheme.AudioKindOf(Garden, path));
        Assert.Equal("2612/261210-cloudberry-garden-l.html", LessonUrlScheme.ListeningPagePath(Garden));
    }
}

/// <summary>
/// 其他難度（Level 0–2、4–5）的聽力頁解析與網址規則：每個難度有自己的聽力頁（<c>-0l.html</c>）與 5 個音檔（<c>-0ss.mp3</c>…），
/// 沒有北美／英國口音之分。樣本是仿製原站 <c>-0l.html</c> 結構的虛構頁面（<c>scripts/generate-fictional-fixtures.py</c> 產生）。
/// </summary>
public sealed class LevelListeningParserTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612");
    private static readonly LessonKey Garden = new(new DateOnly(2026, 12, 10), "cloudberry-garden");
    private static readonly LessonKey Fox = new(new DateOnly(2026, 12, 7), "clockwork-fox");

    private static string Page(string name) => File.ReadAllText(Path.Combine(Root, name));

    [Theory]
    [InlineData("261210-cloudberry-garden-0l.html", 0)]
    [InlineData("261210-cloudberry-garden-1l.html", 1)]
    [InlineData("261210-cloudberry-garden-2l.html", 2)]
    public void Easier_課其他難度的聽力頁解析出_5_種語速(string file, int level)
    {
        var kinds = ListeningParser.ParseAudioKinds(Garden, Difficulty.Easier, level, Page(file));

        Assert.Equal([AudioKind.Slowest, AudioKind.Slower, AudioKind.Medium, AudioKind.Faster, AudioKind.Fastest], kinds);
    }

    [Theory]
    [InlineData("261207-clockwork-fox-4l.html", 4)]
    [InlineData("261207-clockwork-fox-5l.html", 5)]
    public void Harder_課其他難度的聽力頁解析出_5_種語速(string file, int level)
    {
        var kinds = ListeningParser.ParseAudioKinds(Fox, Difficulty.Harder, level, Page(file));

        Assert.Equal([AudioKind.Slowest, AudioKind.Slower, AudioKind.Medium, AudioKind.Faster, AudioKind.Fastest], kinds);
    }

    [Fact]
    public void 別的難度的音檔不算這個難度的音檔()
    {
        // Level 1 的聽力頁裡只有 Level 0 的音檔，與主課程頁（Level 3）的音檔：都不是 Level 1 的
        const string html = """
            <audio><source src="261210-cloudberry-garden-0ss.mp3"></audio>
            <audio><source src="261210-cloudberry-garden.mp3"></audio>
            <audio><source src="261210-cloudberry-garden-1f.mp3?x=1"></audio>
            """;

        Assert.Equal([AudioKind.Faster], ListeningParser.ParseAudioKinds(Garden, Difficulty.Easier, 1, html));
        Assert.Throws<ListeningParseException>(() => ListeningParser.ParseAudioKinds(Garden, Difficulty.Easier, 2, html));
    }

    [Fact]
    public void 主課程頁的聽力頁不會被當成其他難度的音檔()
    {
        var main = File.ReadAllText(Path.Combine(Root, "261210-cloudberry-garden-l.html"));

        Assert.Throws<ListeningParseException>(() => ListeningParser.ParseAudioKinds(Garden, Difficulty.Easier, 0, main));
    }

    [Theory]
    [InlineData(AudioKind.Slowest, "2612/261210-cloudberry-garden-0ss.mp3")]
    [InlineData(AudioKind.Slower, "2612/261210-cloudberry-garden-0s.mp3")]
    [InlineData(AudioKind.Medium, "2612/261210-cloudberry-garden-0.mp3")]
    [InlineData(AudioKind.Faster, "2612/261210-cloudberry-garden-0f.mp3")]
    [InlineData(AudioKind.Fastest, "2612/261210-cloudberry-garden-0ff.mp3")]
    public void 其他難度的音檔網址規則與辨識互為反向(AudioKind kind, string path)
    {
        Assert.Equal(path, LessonUrlScheme.AudioPath(Garden, Difficulty.Easier, 0, kind));
        Assert.Equal(kind, LessonUrlScheme.AudioKindOf(Garden, Difficulty.Easier, 0, path));
    }

    [Fact]
    public void 聽力頁網址與難度的對應()
    {
        Assert.Equal("2612/261210-cloudberry-garden-l.html", LessonUrlScheme.ListeningPagePath(Garden, Difficulty.Easier, 3));
        Assert.Equal("2612/261210-cloudberry-garden-2l.html", LessonUrlScheme.ListeningPagePath(Garden, Difficulty.Easier, 2));
        Assert.Equal("2612/261207-clockwork-fox-l.html", LessonUrlScheme.ListeningPagePath(Fox, Difficulty.Harder, 6));
        Assert.Equal("2612/261207-clockwork-fox-4l.html", LessonUrlScheme.ListeningPagePath(Fox, Difficulty.Harder, 4));
        Assert.Equal([0, 1, 2], LessonUrlScheme.OtherLevelsOf(Difficulty.Easier));
        Assert.Equal([4, 5], LessonUrlScheme.OtherLevelsOf(Difficulty.Harder));
        // 主課程頁的音檔規則不變（含北美／英國口音）
        Assert.Equal("2612/261207-clockwork-fox-a.mp3", LessonUrlScheme.AudioPath(Fox, Difficulty.Harder, 6, AudioKind.MediumAmerican));
        Assert.Throws<ArgumentOutOfRangeException>(() => LessonUrlScheme.ListeningPagePath(Garden, Difficulty.Easier, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => LessonUrlScheme.AudioPath(Garden, Difficulty.Easier, 0, AudioKind.MediumAmerican));
    }
}
