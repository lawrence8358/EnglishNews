using EnglishNews.Core.Exercises;
using EnglishNews.Core.Parsing;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 解析器樣本測試：虛構的主課程頁與 PDF（<c>tests/fixtures/source-site</c>）→ 主課程頁各練習的題目與答案。
/// PDF 的 ANSWERS 有單字配對、是非、同義字配對、閱讀選擇題；片語配對與兩種聽力題的答案由課文推出。
/// </summary>
public sealed class MainPageExerciseParserTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612");
    private const string Garden = "261210-cloudberry-garden";
    private const string Fox = "261207-clockwork-fox";

    private static string Html(string slug) => File.ReadAllText(Path.Combine(Root, slug + ".html"));

    private static string Pdf(string slug) => MainPageExerciseParser.ReadPdfAnswers(File.ReadAllBytes(Path.Combine(Root, slug + ".pdf")));

    private static IReadOnlyList<MainPageExercise> Parse(string slug) => MainPageExerciseParser.Parse(Html(slug), Pdf(slug));

    private static MainPageExercise Kind(IReadOnlyList<MainPageExercise> all, ExerciseKind kind) => all.Single(e => e.Kind == kind);

    [Theory]
    [InlineData(Garden)]
    [InlineData(Fox)]
    public void 兩課樣本解析出主課程頁的七種練習_每一題都對應到答案(string slug)
    {
        var all = Parse(slug);

        Assert.Equal(
            [
                (ExerciseKind.VocabularyMatch, 14), (ExerciseKind.TrueFalse, 8), (ExerciseKind.SynonymMatch, 10),
                (ExerciseKind.PhraseMatch, 10), (ExerciseKind.ListeningChoice, 10), (ExerciseKind.ListeningGap, 12),
                (ExerciseKind.ReadingQuiz, 10),
            ],
            all.Select(e => (e.Kind, e.Questions.Count)));
        Assert.All(all, e =>
        {
            Assert.Empty(e.Problems);
            Assert.Equal(Enumerable.Range(0, e.Questions.Count), e.Questions.Select(q => q.Position));
            Assert.All(e.Questions, q => Assert.NotEmpty(q.Answers));
            // 選項題的答案一定是選項之一；配對題的答案一定在右欄
            Assert.All(e.Questions, q => Assert.All(q.Answers, a =>
                Assert.Contains(a, q.Options.Count > 0 ? q.Options : e.Bank.Count > 0 ? e.Bank : q.Answers)));
        });
    }

    [Fact]
    public void PDF_答案與虛構題目依題號配對()
    {
        var all = Parse(Garden);
        var vocabulary = Kind(all, ExerciseKind.VocabularyMatch);
        Assert.Equal("journal", vocabulary.Questions[0].Prompt);
        Assert.Equal(["A small publication read by the villagers."], vocabulary.Questions[0].Answers);
        Assert.Equal("keepers of seeds", vocabulary.Questions[12].Prompt);
        Assert.Equal(["The oak birds who look after the seeds."], vocabulary.Questions[12].Answers);
        Assert.Equal("PDF", vocabulary.AnswerSource);
        var trueFalse = Kind(all, ExerciseKind.TrueFalse);
        Assert.Equal("The greenhouse floats beneath the ocean.", trueFalse.Questions[0].Prompt);
        Assert.Equal(["True", "False"], trueFalse.Questions[0].Options);
        Assert.Equal(["False", "True", "True", "False", "True", "False", "True", "False"], trueFalse.Questions.Select(q => q.Answers.Single()));
        var synonym = Kind(all, ExerciseKind.SynonymMatch);
        Assert.Equal(Synonyms, synonym.Bank);
        Assert.Equal(Synonyms, synonym.Questions.Select(q => q.Answers.Single()));
        var quiz = Kind(all, ExerciseKind.ReadingQuiz);
        Assert.Equal("What is the greenhouse called?", quiz.Questions[0].Prompt);
        Assert.Equal(["Inkbridge", "Cloudberry", "Silvermoon", "Bluebell"], quiz.Questions[0].Options);
        Assert.Equal(["Cloudberry", "oak seed boxes", "a balloon pilot", "blue", "brass", "before breakfast", "paper fish", "violet soup", "pumpkins", "warm blankets"], quiz.Questions.Select(q => q.Answers.Single()));
    }

    private static readonly string[] Synonyms = ["christened", "capped", "happy", "weighty", "compact", "least old", "calm", "talked", "shine", "cosy"];

    [Fact]
    public void Harder_選擇題第十題在段落外也解析得到()
    {
        var quiz = Kind(Parse(Fox), ExerciseKind.ReadingQuiz);
        Assert.Equal(10, quiz.Questions.Count);
        Assert.Equal("What did the friends bake?", quiz.Questions[9].Prompt);
        Assert.Equal(["a paper boat", "a musical loaf", "a blue box", "a glass ladder"], quiz.Questions[9].Options);
        Assert.Equal(["a musical loaf"], quiz.Questions[9].Answers);
    }

    [Fact]
    public void 片語與聽力由虛構課文推出_保留連字號與分段()
    {
        var all = Parse(Fox);
        var phrase = Kind(all, ExerciseKind.PhraseMatch);
        Assert.Equal("課文", phrase.AnswerSource);
        Assert.Equal("A clockwork fox has", phrase.Questions[0].Prompt);
        Assert.Equal(["uncovered a hidden tunnel beneath the town bakery."], phrase.Questions[0].Answers);
        Assert.Equal(["sought-after recipe waited in a walnut chest."], phrase.Questions[9].Answers);
        var choice = Kind(all, ExerciseKind.ListeningChoice);
        Assert.Equal("A clockwork fox has ______", choice.Questions[0].Prompt);
        Assert.Equal(["a purple umbrella", "an empty bottle", "a glass button", "uncovered a hidden tunnel beneath the town bakery."], choice.Questions[0].Options);
        Assert.Equal(["uncovered a hidden tunnel beneath the town bakery."], choice.Questions[0].Answers);
        var gap = Kind(all, ExerciseKind.ListeningGap);
        Assert.Equal("A clockwork fox has ", gap.Questions[0].Prompt);
        Assert.Equal(["uncovered"], gap.Questions[0].Answers);
        Assert.Contains("\n\nThe polished lid ", gap.Questions[6].Prompt);
        Assert.Equal(["reflects"], gap.Questions[6].Answers);
        Assert.EndsWith("a delicious discovery.", gap.Ending);
    }

    [Fact]
    public void Easier_聽力填空保留課文大小寫與原答案()
    {
        var gap = Kind(Parse(Garden), ExerciseKind.ListeningGap);
        Assert.Equal(["called", "covered", "is", "lent", "was", "whispered", "came", "was", "measured", "were", "spoke", "would"], gap.Questions.Select(q => q.Answers.Single()));
    }

    [Fact]
    public void 取不到_PDF_時_PDF_來源的練習照樣列出題目但沒有答案_課文推出的不受影響()
    {
        var all = MainPageExerciseParser.Parse(Html(Garden), pdfAnswers: null);

        foreach (var kind in new[] { ExerciseKind.VocabularyMatch, ExerciseKind.SynonymMatch, ExerciseKind.TrueFalse, ExerciseKind.ReadingQuiz })
        {
            var exercise = Kind(all, kind);
            Assert.NotEmpty(exercise.Questions);
            Assert.All(exercise.Questions, q => Assert.Empty(q.Answers));
            Assert.Contains("取不到 PDF", Assert.Single(exercise.Problems));
        }
        Assert.All(Kind(all, ExerciseKind.PhraseMatch).Questions, q => Assert.NotEmpty(q.Answers));
        Assert.All(Kind(all, ExerciseKind.ListeningGap).Questions, q => Assert.NotEmpty(q.Answers));
    }

    [Fact]
    public void PDF_缺某個區段或題數對不上時_該練習沒有答案並說明原因()
    {
        var pdf = Pdf(Garden);
        var withoutSynonyms = pdf.Replace("SYNONYM MATCH", "SOMETHING ELSE");
        var all = MainPageExerciseParser.Parse(Html(Garden), withoutSynonyms);
        var synonym = Kind(all, ExerciseKind.SynonymMatch);
        Assert.All(synonym.Questions, q => Assert.Empty(q.Answers));
        Assert.Equal("同義字配對：PDF 的 ANSWERS 找不到「SYNONYM MATCH」", Assert.Single(synonym.Problems));
        Assert.Empty(Kind(all, ExerciseKind.VocabularyMatch).Problems);

        // 主課程頁的是非題多一題：題數對不上，不猜
        var html = Html(Garden).Replace(
            "<li>The greenhouse floats beneath the ocean.",
            "<li>An extra statement.<strong> T / F</strong></li><li>The greenhouse floats beneath the ocean.");
        var trueFalse = Kind(MainPageExerciseParser.Parse(html, pdf), ExerciseKind.TrueFalse);
        Assert.Equal(9, trueFalse.Questions.Count);
        Assert.All(trueFalse.Questions, q => Assert.Empty(q.Answers));
        Assert.Contains("主課程頁有 9 題，PDF 的「TRUE / FALSE」答案有 8 個", Assert.Single(trueFalse.Problems));
    }

    [Fact]
    public void 課文中對不到的聽力題與片語_只有那一題沒有答案()
    {
        var html = System.Text.RegularExpressions.Regex.Replace(
            Html(Garden).Replace("<li>The garden </li>", "<li>make a cup of </li>"),
            @"6\)\s+The beetle", "6) An unknown robot");
        var all = MainPageExerciseParser.Parse(html, Pdf(Garden));

        var phrase = Kind(all, ExerciseKind.PhraseMatch);
        Assert.Empty(phrase.Questions[8].Answers);
        Assert.Equal(9, phrase.Questions.Count(q => q.Answers.Count > 0));
        Assert.Equal("片語配對第 9 題「make a cup of」：課文中找不到可以接上的片語", Assert.Single(phrase.Problems));

        var choice = Kind(all, ExerciseKind.ListeningChoice);
        Assert.Empty(choice.Questions[5].Answers);
        Assert.Equal("聽力選擇題第 6 題：課文中找不到符合的選項", Assert.Single(choice.Problems));
    }

    [Fact]
    public void 主課程頁沒有這些區塊時沒有主課程頁練習()
    {
        Assert.Empty(MainPageExerciseParser.Parse("<html><body><div id='main'><p>Hello</p></div></body></html>", Pdf(Garden)));
    }
}
