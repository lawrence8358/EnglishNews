using EnglishNews.Core.Parsing;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 解析器樣本測試（#11）：輸入自行撰寫的冠詞、介系詞、重組句子練習頁，檢查解析出的題目、選項與答案。
/// 原站改版時這一層最先壞。
/// </summary>
public sealed class GrammarParserTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612");

    private static string Page(string slug, string suffix) => File.ReadAllText(Path.Combine(Root, $"{slug}-{suffix}.html"));

    [Fact]
    public void 冠詞練習解析出_17_格的下拉選項與答案_字庫不當作逐格提示()
    {
        var exercise = HotPotatoesParser.ParseChoices(Page("261210-cloudberry-garden", "articles"));

        Assert.Equal(17, exercise.Gaps.Count);
        Assert.Empty(exercise.WordBank);
        Assert.Equal(Enumerable.Range(0, 17), exercise.Gaps.Select(g => g.Position));
        Assert.Equal(
            ["the", "a", "the", "an", "The", "a", "an", "the", "a", "the", "an", "a", "the", "an", "a", "the", "a"],
            exercise.Gaps.Select(g => Assert.Single(g.Answers)));
        Assert.All(exercise.Gaps, g =>
        {
            Assert.Equal(["a", "an", "the"], g.Options);
            Assert.Null(g.Hint);
            Assert.Equal(string.Empty, g.Suffix);
        });
        Assert.Equal("Mira watches ", exercise.Gaps[0].Before);
        Assert.Equal(" moon. A beetle carries ", exercise.Gaps[1].Before);
    }

    [Fact]
    public void 冠詞練習的選項是頁面上每一格的下拉選項_大小寫照原站()
    {
        var exercise = HotPotatoesParser.ParseChoices(Page("261207-clockwork-fox", "articles"));

        Assert.Equal(15, exercise.Gaps.Count);
        Assert.All(exercise.Gaps, g => Assert.Equal(["A", "An", "The"], g.Options));
        Assert.Equal(["A", "The", "an", "the"], exercise.Gaps.Take(4).Select(g => Assert.Single(g.Answers)));
    }

    [Fact]
    public void 介系詞練習解析出每一格的選項與答案()
    {
        var garden = HotPotatoesParser.ParseChoices(Page("261210-cloudberry-garden", "prepositions"));
        Assert.Equal(17, garden.Gaps.Count);
        Assert.Equal(
            ["on", "with", "under", "above", "beside", "behind", "in", "on", "under", "beside", "behind", "with", "above", "in", "under", "on", "beside"],
            garden.Gaps.Select(g => Assert.Single(g.Answers)));
        Assert.All(garden.Gaps, g => Assert.Equal(["above", "behind", "beside", "in", "on", "under", "with"], g.Options));
        Assert.All(garden.Gaps, g => Assert.Null(g.Hint));

        var fox = HotPotatoesParser.ParseChoices(Page("261207-clockwork-fox", "prepositions"));
        Assert.Equal(15, fox.Gaps.Count);
        Assert.Equal(["behind", "beside", "under", "with", "above", "on"], fox.Gaps.Take(6).Select(g => Assert.Single(g.Answers)));
        Assert.All(fox.Gaps, g => Assert.Equal(["above", "behind", "beside", "in", "on", "under", "with"], g.Options));
    }

    [Fact]
    public void 重組句子解析出去掉編號的打亂字詞_句尾標點固定_答案是整句()
    {
        var exercise = HotPotatoesParser.ParseJumble(Page("261210-cloudberry-garden", "jumble"));

        Assert.Equal(10, exercise.Gaps.Count);
        Assert.Empty(exercise.WordBank);
        Assert.Equal(string.Empty, exercise.Ending);

        var first = exercise.Gaps[0];
        Assert.Equal("above moonflowers grows warm the town Mira .", first.Before);
        Assert.Equal(["above", "moonflowers", "grows", "warm", "the", "town", "Mira"], first.Options);
        Assert.Equal(".", first.Suffix);
        Assert.Equal(["Mira grows warm moonflowers above the town."], first.Answers);
        Assert.Null(first.Hint);

        // 同一個字出現多次（the、the、The）各自是一個字詞
        var eighth = exercise.Gaps[7];
        Assert.Equal(["clouds", "above", "watch", "the", "the", "The", "birds", "garden"], eighth.Options);
        Assert.Equal(["The birds watch the clouds above the garden."], eighth.Answers);

        Assert.Equal("The garden welcomes travellers with violet soup.", exercise.Gaps[4].Answers.Single());
        Assert.Equal("A patient dragon measures the round pumpkins.", exercise.Gaps[5].Answers.Single());
    }

    [Theory]
    [InlineData("261210-cloudberry-garden")]
    [InlineData("261207-clockwork-fox")]
    public void 重組句子每題的字詞加上句尾標點剛好等於答案的字詞_沒有多或少(string slug)
    {
        var exercise = HotPotatoesParser.ParseJumble(Page(slug, "jumble"));

        Assert.Equal(10, exercise.Gaps.Count);
        Assert.All(exercise.Gaps, gap =>
        {
            var answer = Assert.Single(gap.Answers);
            // 句尾標點黏在最後一個字詞上，扣掉後兩邊字詞相同；原站把句首字詞改小寫出題，所以不分大小寫
            Assert.EndsWith(gap.Suffix, answer);
            var words = answer[..^gap.Suffix.Length].Split(' ');
            Assert.Equal(words.Select(w => w.ToLowerInvariant()).Order(), gap.Options.Select(w => w.ToLowerInvariant()).Order());
        });
    }

    [Fact]
    public void 頁面缺少選項或字詞時丟出明確錯誤_原站改版時能看出來()
    {
        var noOptions = """
            <div id="Instructions">a the</div>
            <div class="ClozeBody">Go <span class="GapSpan" id="GapSpan0"><select id="Gap0"><option value="">&#160;</option></select></span> home.</div>
            """;
        var error = Assert.Throws<HotPotatoesParseException>(() => HotPotatoesParser.ParseChoices(noOptions));
        Assert.Contains("選項", error.Message);

        var noWords = """
            <div class="ClozeBody">1. <span class="GapSpan" id="GapSpan0"><input id="Gap0"></span></div>
            """;
        Assert.Throws<HotPotatoesParseException>(() => HotPotatoesParser.ParseJumble(noWords));
    }
}
