using EnglishNews.Core.Parsing;

namespace EnglishNews.Api.Tests;

/// <summary>解析器樣本測試：輸入自行撰寫的 Hot Potatoes 練習頁，檢查解析出的題目、提示與答案。</summary>
public sealed class HotPotatoesParserTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612");

    private static ClozeExercise Parse(string slug) => HotPotatoesParser.ParseCloze(File.ReadAllText(Path.Combine(Root, slug + "-grammar.html")));

    [Fact]
    public void Harder_課的動詞時態填空解析出_20_格的課文_原形動詞與答案()
    {
        var exercise = Parse("261207-clockwork-fox");

        Assert.Equal(20, exercise.Gaps.Count);
        Assert.Equal(Enumerable.Range(0, 20), exercise.Gaps.Select(g => g.Position));
        Assert.Equal(
            ["uncover", "prepare", "wake", "find", "consider", "be", "sort", "continue", "overtake", "seek",
             "reflect", "attract", "become", "become", "decide", "learn", "want", "be", "do", "view"],
            exercise.WordBank);
        Assert.Equal(
            ["uncovered", "preparing", "woke", "found", "considering", "was", "sorted", "continue", "overtake", "sought",
             "reflects", "attracted", "becoming", "becoming", "decided"],
            exercise.Gaps.Take(15).Select(g => Assert.Single(g.Answers)));
        Assert.All(exercise.Gaps, g => Assert.Equal(exercise.WordBank[g.Position], g.Hint));

        Assert.Equal("A clockwork fox has ", exercise.Gaps[0].Before);
        Assert.Equal(" a hidden tunnel beneath the town bakery. Its friends are ", exercise.Gaps[1].Before);
        Assert.Equal(" the slow pastry cart before sunset. A much ", exercise.Gaps[9].Before);
        // 原文的 <br /><br /> 是分段；空格與後面的標點之間沒有空白
        Assert.Equal("-after recipe waited in a walnut chest.\n\nThe polished lid ", exercise.Gaps[10].Before);
        Assert.Equal(" the adventure as the beginning of a delicious friendship. A journal described the destination as a delicious discovery.", exercise.Ending);
        Assert.StartsWith(", the small explorers can follow the sparks. They might ", exercise.Gaps[8].Before);
        Assert.All(exercise.Gaps, g => Assert.DoesNotContain("<", g.Before));
    }

    [Fact]
    public void Easier_課的動詞時態填空解析出正確答案()
    {
        var exercise = Parse("261210-cloudberry-garden");

        Assert.Equal(20, exercise.Gaps.Count);
        Assert.Equal("call", exercise.Gaps[0].Hint);
        Assert.Equal(["called"], exercise.Gaps[0].Answers);
        Assert.Equal(["covered"], exercise.Gaps[1].Answers);
        Assert.Equal(["is"], exercise.Gaps[2].Answers);
        Assert.Equal(["lent"], exercise.Gaps[3].Answers);
        Assert.Equal(["shape"], exercise.Gaps[19].Answers);
        Assert.Equal("A rooftop greenhouse has been ", exercise.Gaps[0].Before);
        Assert.All(exercise.Gaps, g => Assert.NotEmpty(g.Answers));
    }

    [Fact]
    public void 同一格有多個可接受答案時全部保留_跳脫字元會解開()
    {
        var html = """
            <div id="Instructions">go</div>
            <div class="ClozeBody">She <span class="GapSpan" id="GapSpan0"><input id="Gap0"></span> home.</div>
            <script>
            I[0][1][0][0] = 'went';
            I[0][1][1][0] = 'has gone';
            I[0][1][2][0] = 'didn\'t go';
            </script>
            """;
        var exercise = HotPotatoesParser.ParseCloze(html);

        var gap = Assert.Single(exercise.Gaps);
        Assert.Equal(["went", "has gone", "didn't go"], gap.Answers);
        Assert.Equal("go", gap.Hint);
        Assert.Equal(" home.", exercise.Ending);
    }

    [Fact]
    public void 頁內沒有答案陣列時每格答案為空_原站改版找不到題目時丟出明確錯誤()
    {
        var html = File.ReadAllText(Path.Combine(Root, "261210-cloudberry-garden-grammar.html"));
        var withoutAnswers = System.Text.RegularExpressions.Regex.Replace(html, @"I\[\d+\]\[1\]\[\d+\]\[0\] = '[^']*';", string.Empty);

        var exercise = HotPotatoesParser.ParseCloze(withoutAnswers);
        Assert.Equal(20, exercise.Gaps.Count);
        Assert.All(exercise.Gaps, g => Assert.Empty(g.Answers));

        var error = Assert.Throws<HotPotatoesParseException>(() => HotPotatoesParser.ParseCloze("<html><body><p>改版了</p></body></html>"));
        Assert.Contains("ClozeBody", error.Message);
    }
}
