using EnglishNews.Core.Parsing;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 解析器樣本測試（次要 seam）：輸入仿製結構的虛構頁面樣本（<c>tests/fixtures/source-site</c>），
/// 檢查解析出的課文段落，且不含廣告與宣傳文字。原站改版時這層最先壞。
/// </summary>
public sealed class ReadingParserTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612");

    private const string Garden = "261210-cloudberry-garden";
    private const string Fox = "261207-clockwork-fox";

    /// <summary>原站課文以外的文字：廣告、分享按鈕、宣傳區塊、來源與導覽。出現在課文裡就代表沒清乾淨。</summary>
    private static readonly string[] NotReading =
    [
        "adsbygoogle", "Advertisement", "e-BOOK", "Fixture Author", "Help Support", "Facebook", "Tweet", "Share",
        "Try the same news story", "Make sure you try all", "Sources", "example.com", "sample.invalid",
        "PRINT", "SPEED READING", "Speed 1", "Online activities", "printable", "Level 0", "Level 3", "Level 6",
        "<", ">", "&nbsp;", "&amp;", " ",
    ];

    private static string Page(string name) => File.ReadAllText(Path.Combine(Root, name));

    [Fact]
    public void Easier_課_Level_0_頁解析出兩段課文()
    {
        var paragraphs = ReadingParser.ParseLevelPage(Page($"{Garden}-0.html"));

        Assert.Equal(2, paragraphs.Count);
        Assert.StartsWith("Cloudberry is a garden above the town.", paragraphs[0]);
        Assert.EndsWith("The children bring their lunch in baskets.", paragraphs[0]);
        Assert.StartsWith("The wind moves the garden very slowly.", paragraphs[1]);
        Assert.EndsWith("Everyone hopes the warm seeds will wake up soon.", paragraphs[1]);
        AssertCleanReading(paragraphs);
    }

    [Fact]
    public void 主課程頁是_Easier_課的_Level_3_只取課文不含頁面其他區塊()
    {
        var paragraphs = ReadingParser.ParseLevelPage(Page($"{Garden}.html"));

        Assert.Equal(2, paragraphs.Count);
        Assert.StartsWith("A rooftop greenhouse has been called Cloudberry by a warm town journal.", paragraphs[0]);
        Assert.Contains("The beetle whispered: \"Please water the moonflowers before breakfast.\"", paragraphs[0]);
        Assert.EndsWith("Her next experiment will shape a new kind of rooftop harvest.", paragraphs[1]);
        AssertCleanReading(paragraphs);
    }

    [Theory]
    [InlineData($"{Fox}-4.html", "A clockwork fox is exploring a tunnel below the bakery.", "next winter.")]
    [InlineData($"{Fox}-5.html", null, null)]
    [InlineData($"{Fox}.html", "A clockwork fox has uncovered a hidden tunnel beneath the town bakery.", "A journal described the destination as a delicious discovery.")]
    public void Harder_課各_Level_頁解析出課文(string page, string? firstSentence, string? ending)
    {
        var paragraphs = ReadingParser.ParseLevelPage(Page(page));

        Assert.Equal(2, paragraphs.Count);
        if (firstSentence is not null) Assert.StartsWith(firstSentence, paragraphs[0]);
        if (ending is not null) Assert.EndsWith(ending, paragraphs[1]);
        AssertCleanReading(paragraphs);
    }

    [Fact]
    public void Easier_課的_r_頁有_Level_0_到_3_且與各_Level_頁的課文對得上()
    {
        var graded = ReadingParser.ParseGradedReadings(Page($"{Garden}-r.html"));

        Assert.Equal([0, 1, 2, 3], graded.Keys);
        AssertSameReading(ReadingParser.ParseLevelPage(Page($"{Garden}-0.html")), graded[0]);
        AssertSameReading(ReadingParser.ParseLevelPage(Page($"{Garden}-1.html")), graded[1]);
        AssertSameReading(ReadingParser.ParseLevelPage(Page($"{Garden}-2.html")), graded[2]);
        AssertSameReading(ReadingParser.ParseLevelPage(Page($"{Garden}.html")), graded[3]);
        Assert.All(graded.Values, AssertCleanReading);
    }

    [Fact]
    public void Harder_課的_r_頁只有_Level_4_到_6()
    {
        var graded = ReadingParser.ParseGradedReadings(Page($"{Fox}-r.html"));

        Assert.Equal([4, 5, 6], graded.Keys);
        AssertSameReading(ReadingParser.ParseLevelPage(Page($"{Fox}-4.html")), graded[4]);
        AssertSameReading(ReadingParser.ParseLevelPage(Page($"{Fox}-5.html")), graded[5]);
        AssertSameReading(ReadingParser.ParseLevelPage(Page($"{Fox}.html")), graded[6]);
        Assert.All(graded.Values, AssertCleanReading);
    }

    /// <summary>
    /// -r.html 與 Level 頁是同一篇課文，但原站偶爾只修正其中一頁的錯字，
    /// 所以比對段落數與每段開頭，不要求逐字相同。
    /// </summary>
    private static void AssertSameReading(IReadOnlyList<string> levelPage, IReadOnlyList<string> graded)
    {
        Assert.Equal(levelPage.Count, graded.Count);
        for (var i = 0; i < levelPage.Count; i++)
        {
            Assert.Equal(levelPage[i][..40], graded[i][..40]);
        }
    }

    [Fact]
    public void 課文區塊裡的廣告與分享按鈕會被移除()
    {
        const string html = """
            <html><body><div id="primary"><article>
              <div class="sharing"><a href="https://twitter.com/share" class="twitter-share-button">Tweet</a></div>
              <p>First sentence of the story.<script>var ads = 1;</script> Second sentence.<br><br>
              <ins class="adsbygoogle">Advertisement</ins>Another paragraph here.</p>
              <p>Try the same news story at these levels: Level 1</p>
            </article></div></body></html>
            """;

        var paragraphs = ReadingParser.ParseLevelPage(html);

        Assert.Equal(["First sentence of the story. Second sentence.", "Another paragraph here."], paragraphs);
    }

    [Fact]
    public void 找不到課文區塊時丟出解析失敗與原因()
    {
        var error = Assert.Throws<ReadingParseException>(() => ReadingParser.ParseLevelPage("<html><body><p>Site is down</p></body></html>"));
        Assert.Contains("找不到課文區塊", error.Message);

        var empty = Assert.Throws<ReadingParseException>(() => ReadingParser.ParseLevelPage("<html><body><article><script>x()</script></article></body></html>"));
        Assert.Contains("沒有任何段落", empty.Message);
    }

    [Fact]
    public void 句子切分_引號內的句點與縮寫不誤切()
    {
        var level3 = ReadingParser.ParseLevelPage(Page($"{Garden}.html"));
        var sentences = ReadingText.SplitSentences(level3[0]);

        Assert.Equal("A rooftop greenhouse has been called Cloudberry by a warm town journal.", sentences[0]);
        Assert.Contains("The beetle whispered: \"Please water the moonflowers before breakfast.\"", sentences);
        Assert.Equal(level3[0], string.Join(' ', sentences));

        Assert.Equal(
            ["Mr. Smith went to the U.S. on Monday.", "He said: \"It was great!\"", "Then he left."],
            ReadingText.SplitSentences("Mr. Smith went to the U.S. on Monday. He said: \"It was great!\" Then he left."));
    }

    [Fact]
    public void 字數以英文字計算()
    {
        Assert.Equal(10, ReadingText.CountWords("The birds would hold a meeting under the apple tree."));
        Assert.Equal(5, ReadingText.CountWords("The garden has blue boxes."));
    }

    private static void AssertCleanReading(IReadOnlyList<string> paragraphs)
    {
        Assert.NotEmpty(paragraphs);
        foreach (var paragraph in paragraphs)
        {
            Assert.Equal(paragraph.Trim(), paragraph);
            Assert.DoesNotContain("  ", paragraph);
            foreach (var noise in NotReading)
            {
                Assert.False(paragraph.Contains(noise, StringComparison.Ordinal), $"課文不應包含「{noise}」：{paragraph}");
            }
        }
    }
}
