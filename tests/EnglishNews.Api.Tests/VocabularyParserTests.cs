using EnglishNews.Core.Parsing;

namespace EnglishNews.Api.Tests;

public sealed class VocabularyParserTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612");

    [Theory]
    [InlineData("261210-cloudberry-garden", "journal", "A small publication read by the villagers.", "A rooftop greenhouse has been called Cloudberry by a warm town journal.")]
    [InlineData("261207-clockwork-fox", "uncovered", "Made the secret tunnel visible.", "A clockwork fox has uncovered a hidden tunnel beneath the town bakery.")]
    public void 虛構主頁與_PDF_答案解析出正確單字解釋及課文例句(string slug, string word, string definition, string example)
    {
        var html = File.ReadAllText(Path.Combine(Root, slug + ".html"));
        var answers = VocabularyParser.ReadPdfAnswers(File.ReadAllBytes(Path.Combine(Root, slug + ".pdf")));
        var words = VocabularyParser.Parse(html, answers);

        Assert.Equal(14, words.Count);
        Assert.Equal(Enumerable.Range(1, 14), words.Select(w => w.Position));
        Assert.Equal(word, words[0].Word);
        Assert.Equal(definition, words[0].Definition);
        Assert.Equal(example, words[0].Example);
        Assert.All(words, w =>
        {
            Assert.False(string.IsNullOrWhiteSpace(w.Definition));
            Assert.False(string.IsNullOrWhiteSpace(w.Example));
            Assert.DoesNotContain("<", w.Word);
            Assert.DoesNotContain("&nbsp;", w.Definition);
        });
        if (slug.Contains("garden"))
        {
            var phrase = Assert.Single(words, w => w.Word == "keepers of seeds");
            Assert.Equal("The oak birds who look after the seeds.", phrase.Definition);
            Assert.Equal("The eleven keepers of seeds were oak birds on the fence.", phrase.Example);
        }
    }

    [Fact]
    public void 缺少配對答案時保留單字與例句_絕不使用同列錯誤解釋()
    {
        var words = VocabularyParser.Parse(File.ReadAllText(Path.Combine(Root, "261210-cloudberry-garden.html")));
        Assert.Equal(14, words.Count);
        Assert.All(words, w => Assert.Null(w.Definition));
        Assert.NotNull(words[0].Example);
    }

    [Fact]
    public void 沒有_Vocabulary_區段時回空清單() => Assert.Empty(VocabularyParser.Parse("<h3>Advertisement</h3><table><tr><td>1.</td><td>fake</td><td>a.</td><td>廣告</td></tr></table>"));

    [Theory]
    [InlineData("SYNONYM MATCH (p.5) 1. a 2. b")]
    [InlineData("ANSWERS VOCABULARY (p.4) 1. a 1. b")]
    [InlineData("ANSWERS VOCABULARY (p.4) 1. a 2. a")]
    public void 其他練習或有歧義的答案不當成單字解釋(string answers)
    {
        var words = VocabularyParser.Parse(File.ReadAllText(Path.Combine(Root, "261210-cloudberry-garden.html")), answers);
        Assert.All(words, w => Assert.Null(w.Definition));
    }
}
