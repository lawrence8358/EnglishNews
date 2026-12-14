using EnglishNews.Core.Parsing;

namespace EnglishNews.Api.Tests;

/// <summary>解析器樣本測試：輸入自行撰寫的聽寫、拼字與去掉字母還原頁，檢查解析出的答案句、題目與音檔連結。</summary>
public sealed class DictationSpellingParserTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612");

    private static string Page(string slug, string suffix) => File.ReadAllText(Path.Combine(Root, slug + suffix + ".html"));

    private const string Garden = "261210-cloudberry-garden";
    private const string Fox = "261207-clockwork-fox";

    [Fact]
    public void 聽寫答案頁解析出_10_句答案句()
    {
        var sentences = DictationSpellingParser.ParseDictationAnswers(Page(Garden, "-dictations"));

        Assert.Equal(10, sentences.Count);
        Assert.Equal("A rooftop greenhouse was described in the town journal.", sentences[0]);
        Assert.Equal("The frog played a brass flute.", sentences[5]);
        Assert.Equal("A warm blanket covered every seed box.", sentences[9]);

        var harder = DictationSpellingParser.ParseDictationAnswers(Page(Fox, "-dictations"));
        Assert.Equal(10, harder.Count);
        Assert.All(harder, s => Assert.EndsWith(".", s));
        Assert.DoesNotContain(harder, s => s.Contains("Answer") || s.Contains("Dictation"));
    }

    [Fact]
    public void 聽寫頁與拼字頁的音檔連結只取檔名()
    {
        Assert.Equal($"{Garden}-01.mp3", DictationSpellingParser.ParseAudioFileName(Page(Garden, "-dictation-01")));
        Assert.Equal($"{Fox}-01.mp3", DictationSpellingParser.ParseAudioFileName(Page(Fox, "-dictation-01")));
        Assert.Equal($"{Garden}-sp.mp3", DictationSpellingParser.ParseAudioFileName(Page(Garden, "-spelling")));

        // 備援的 ogg 與帶路徑、不合法檔名的連結都不採用
        Assert.Null(DictationSpellingParser.ParseAudioFileName("<audio><source src=\"../pages/ogg.ogg\"></audio>"));
        Assert.Null(DictationSpellingParser.ParseAudioFileName("<audio><source src=\"x/../..%2Fevil file.mp3\"></audio>"));
        Assert.Equal("ok-1.mp3", DictationSpellingParser.ParseAudioFileName("<audio controls><source src=\"../other/ok-1.mp3?x=1\"></audio>"));
    }

    [Fact]
    public void 聽音拼字解析出_12_題的前後文字與答案()
    {
        var items = DictationSpellingParser.ParseSpelling(Page(Garden, "-spelling"));

        Assert.Equal(12, items.Count);
        Assert.Equal(Enumerable.Range(0, 12), items.Select(i => i.Position));
        Assert.Equal(
            ["journal", "messenger", "harvest", "reward", "meeting", "contained", "musician", "measured", "senior", "plans", "painted", "shape"],
            items.Select(i => Assert.Single(i.Answers)));
        Assert.Equal("Write the word ", items[0].Before);
        Assert.Equal(" from the story.", items[0].After);
        Assert.Equal("Write the word ", items[5].Before);
        Assert.Equal(" from the story.", items[5].After);
        Assert.Equal("Write the word ", items[7].Before);
        Assert.Equal(" from the story.", items[7].After);
        // 空格在行首：前面沒有文字
        Assert.Equal("Write the word ", items[8].Before);
        Assert.Equal(" from the story.", items[8].After);
        Assert.Equal("Write the word ", items[11].Before);
        Assert.Equal(" from the story.", items[11].After);

        var harder = DictationSpellingParser.ParseSpelling(Page(Fox, "-spelling"));
        Assert.Equal(12, harder.Count);
        Assert.Equal("Write the word ", harder[5].Before);
        Assert.Equal(" from the story.", harder[5].After);
        Assert.Equal("sorted", Assert.Single(harder[5].Answers));
    }

    [Fact]
    public void 去掉字母還原頁把課文切成句子()
    {
        var sentences = DictationSpellingParser.ParseNoLettersSentences(Page(Garden, "-rb"));

        Assert.Equal("A rooftop greenhouse has been called Cloudberry by a warm town journal.", sentences[0]);
        Assert.Equal("Its roof covered a tower of oak seed boxes.", sentences[1]);
        // 引號內的句子連同收尾的引號是一句；連字號前後沒有空白
        Assert.Contains("The beetle whispered: \"Please water the moonflowers before breakfast.\"", sentences.Single(s => s.StartsWith("The beetle whispered")));
        // 分段不會把兩段的字黏在同一句
        Assert.Equal("The garden contained a small pond for paper fish.", sentences.Single(s => s.StartsWith("The garden contained")));
        Assert.Equal("The local messenger came with a pot of violet soup.", sentences.Single(s => s.StartsWith("The local messenger")));
        Assert.StartsWith("Her next experiment will shape", sentences[^1]);
        Assert.All(sentences, s => Assert.DoesNotContain("xxx", s));
        Assert.All(sentences, s => Assert.DoesNotContain("  ", s));
        Assert.All(sentences, s => Assert.Matches(@"[.?!""]$", s));

        var harder = DictationSpellingParser.ParseNoLettersSentences(Page(Fox, "-rb"));
        Assert.StartsWith("A clockwork fox has uncovered a hidden tunnel beneath the town bakery.", harder[0]);
        Assert.Contains(harder, s => s.Contains("flour sprite"));
    }

    [Fact]
    public void 格式不符時丟出解析失敗_不默默變成空題目()
    {
        Assert.Throws<SpellingParseException>(() => DictationSpellingParser.ParseDictationAnswers("<html><body><p>nothing</p></body></html>"));
        Assert.Throws<SpellingParseException>(() => DictationSpellingParser.ParseNoLettersSentences("<script>var Words = new Array();</script>"));
        Assert.Throws<SpellingParseException>(() => DictationSpellingParser.ParseSpelling("<html><body>no cloze</body></html>"));
        // 答案句編號不連續
        Assert.Throws<SpellingParseException>(() => DictationSpellingParser.ParseDictationAnswers(
            "<p><strong>Answer to Dictation 1</strong></p><p>One.</p><p><strong>Answer to Dictation 3</strong></p><p>Three.</p>"));
    }
}
