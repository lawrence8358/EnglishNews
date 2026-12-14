using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 主課程頁練習（PDF 答案解析）的整合測試：管理員觸發同步（假原站讀 repo 的虛構樣本，含 PDF）→
/// 題目 API、提交作答與批改、錯題依成員收集；對應不到答案的題目寫進同步紀錄並標示「此題沒有答案」；
/// PDF 只存本機解析用，API 沒有下載入口。
/// </summary>
public sealed class MainPageExerciseTests : IDisposable
{
    private const string Garden = "2612/261210-cloudberry-garden";

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
            Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
        ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    private async Task<HttpClient> MemberAsync()
    {
        var client = _factory.CreateClient();
        var member = await MemberTestHost.CreateMemberAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await MemberTestHost.SignInAsync(client, member.Id, "1234")).StatusCode);
        return client;
    }

    private async Task<SyncRunResponse> SyncAsync()
    {
        using var admin = await _factory.CreateAdminClientAsync();
        return await RunAsync(admin);
    }

    private static async Task<int> GardenIdAsync(HttpClient client) =>
        (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden").Id;

    private static async Task<ExerciseResponse> ExerciseAsync(HttpClient client, int lessonId, string kind) =>
        (await client.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lessonId}/exercises", Ct))!
            .Exercises.Single(e => e.Kind == kind);

    private static async Task<AttemptResponse> SubmitOkAsync(HttpClient client, int exerciseId, IEnumerable<string> responses)
    {
        var response = await client.PostAsJsonAsync($"/api/me/exercises/{exerciseId}/attempts", new SubmitAttemptRequest([.. responses]), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AttemptResponse>(Ct))!;
    }

    private static async Task<List<MistakeResponse>> MistakesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!;

    [Fact]
    public async Task 同步後主課程頁的練習都有題目與選項_不洩漏答案()
    {
        Assert.Equal("Succeeded", (await SyncAsync()).Status);
        using var anonymous = await _factory.CreateMemberClientAsync();
        var id = await GardenIdAsync(anonymous);

        var raw = await anonymous.GetStringAsync($"/api/lessons/{id}/exercises", Ct);
        Assert.DoesNotContain("\"answers\"", raw);
        var all = (await anonymous.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{id}/exercises", Ct))!;
        string[] kinds = ["vocabulary-match", "synonym-match", "phrase-match", "true-false", "reading-quiz", "listening-choice", "listening-gap"];
        var mainPage = all.Exercises.Where(e => kinds.Contains(e.Kind)).ToList();
        Assert.Equal(kinds, mainPage.Select(e => e.Kind));
        Assert.All(mainPage, e => Assert.True(e.HasAnswers));
        Assert.All(mainPage, e => Assert.Null(e.AnswerProblem));

        // 提示端點不提供主課程頁的練習：提示會直接露出答案
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/exercises/{mainPage[0].Id}/questions/0/hint", Ct)).StatusCode);

        // 配對題：左欄是題目，右欄（依 a、b、c…）是共用的選項
        var vocabulary = all.Exercises.Single(e => e.Kind == "vocabulary-match");
        Assert.Equal(14, vocabulary.Questions.Count);
        Assert.Equal("journal", vocabulary.Questions[0].Prompt);
        Assert.Equal(14, vocabulary.WordBank.Count);
        Assert.Equal("A small publication read by the villagers.", vocabulary.WordBank[0]);
        Assert.All(vocabulary.Questions, q => Assert.Empty(q.Options));

        // 選擇題：每一題有自己的選項
        var choice = all.Exercises.Single(e => e.Kind == "listening-choice");
        Assert.Equal("A rooftop greenhouse has been ______", choice.Questions[0].Prompt);
        Assert.Equal(["a purple umbrella", "an empty bottle", "a glass button", "called Cloudberry by a warm town journal."], choice.Questions[0].Options);

        // 聽力填空：和填空題一樣，題目是這一格之前的課文
        var gap = all.Exercises.Single(e => e.Kind == "listening-gap");
        Assert.Equal(12, gap.Questions.Count);
        Assert.Equal("A rooftop greenhouse has been ", gap.Questions[0].Prompt);
        Assert.EndsWith("a new kind of rooftop harvest.", gap.Ending);
    }

    [Fact]
    public async Task 單字配對可提交作答並批改_錯題依成員收集()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsync();
        var id = await GardenIdAsync(a);
        var vocabulary = await ExerciseAsync(a, id, "vocabulary-match");

        // PDF：1. a 2. b 3. c …；作答送出選中的右欄文字。第 2 題故意選錯，第 3 題沒作答
        var bank = vocabulary.WordBank;
        string[] letters = ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l", "m", "n"];
        var responses = letters.Select(l => bank[l[0] - 'a']).ToArray();
        responses[1] = bank[0];
        responses[2] = "";
        var result = await SubmitOkAsync(a, vocabulary.Id, responses);

        Assert.Equal(12, result.CorrectCount);
        Assert.Equal(14, result.QuestionCount);
        Assert.False(result.Results[1].Correct);
        Assert.Equal(["A visitor who helps look after town affairs."], result.Results[1].Answers);
        Assert.False(result.Results[2].Correct);
        Assert.True(result.Results[0].Correct);

        var mistakes = await MistakesAsync(a);
        Assert.Equal([1, 2], mistakes.Select(m => m.Position).Order());
        Assert.All(mistakes, m => Assert.Equal("vocabulary-match", m.Kind));
        Assert.Contains(mistakes, m => m.Prompt == "messenger" && m.LastResponse == "A small publication read by the villagers.");
        Assert.Empty(await MistakesAsync(b));

        // 成員 B 全部答對：不影響成員 A 的結果與錯題
        var all = await SubmitOkAsync(b, vocabulary.Id, letters.Select(l => bank[l[0] - 'a']));
        Assert.Equal(14, all.CorrectCount);
        Assert.Empty(await MistakesAsync(b));
        Assert.Equal(2, (await MistakesAsync(a)).Count);
    }

    [Fact]
    public async Task 同義字與片語配對_是非題與閱讀選擇題可提交並批改()
    {
        using var a = await MemberAsync();
        await SyncAsync();
        var id = await GardenIdAsync(a);

        var synonym = await ExerciseAsync(a, id, "synonym-match");
        var synonyms = await SubmitOkAsync(a, synonym.Id,
            ["christened", "capped", "happy", "weighty", "compact", "least old", "calm", "talked", "shine", "cosy"]);
        Assert.Equal(10, synonyms.CorrectCount);

        var phrase = await ExerciseAsync(a, id, "phrase-match");
        Assert.Equal("A rooftop greenhouse has been", phrase.Questions[0].Prompt);
        var phrases = await SubmitOkAsync(a, phrase.Id,
            ["called Cloudberry by a warm town journal.", "covered a tower of oak seed boxes.", "is a retired balloon pilot.", "lent every visitor a blue watering can.", "was a cheerful brass beetle.", "whispered: \"Please water the moonflowers before breakfast.\"", "helped the beetle carry a heavy basket.", "win a reward token whenever the last seed wakes.", "was the only way to reach the pond.", "contained a small pond for paper fish."]);
        Assert.Equal(8, phrases.CorrectCount);
        Assert.Equal(["contained a small pond for paper fish."], phrases.Results[8].Answers);

        var trueFalse = await ExerciseAsync(a, id, "true-false");
        Assert.Equal(["True", "False"], trueFalse.Questions[0].Options);
        var tf = await SubmitOkAsync(a, trueFalse.Id, ["False", "True", "True", "False", "True", "False", "True", "True"]);
        Assert.Equal(7, tf.CorrectCount);
        Assert.Equal(["False"], tf.Results[7].Answers);

        var quiz = await ExerciseAsync(a, id, "reading-quiz");
        var quizResult = await SubmitOkAsync(a, quiz.Id, quiz.Questions.Select(q => q.Options[1]));
        // PDF：1. b 2. c 3. d 4. b 5. a 6. a 7. d 8. c 9. d 10. b → 第 1、4、10 題選 b 是對的
        Assert.Equal([0, 3, 9], quizResult.Results.Where(r => r.Correct == true).Select(r => r.Position));

        Assert.Equal(2 + 1 + 7, (await MistakesAsync(a)).Count);
    }

    [Fact]
    public async Task 聽力選擇題與聽力填空可提交作答並批改_錯題依成員收集()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsync();
        var id = await GardenIdAsync(a);

        var choice = await ExerciseAsync(a, id, "listening-choice");
        string[] right = ["called Cloudberry by a warm town journal.", "covered a tower of oak seed boxes.", "is a retired balloon pilot.", "lent every visitor a blue watering can.", "was a cheerful brass beetle.", "whispered: \"Please water the moonflowers before breakfast.\"", "helped the beetle carry a heavy basket.", "win a reward token whenever the last seed wakes.", "contained a small pond for paper fish.", "was the only way to reach the pond."];
        var answers = right.ToArray();
        answers[5] = "a purple umbrella";
        var result = await SubmitOkAsync(a, choice.Id, answers);
        Assert.Equal(9, result.CorrectCount);
        Assert.False(result.Results[5].Correct);
        Assert.Equal(["whispered: \"Please water the moonflowers before breakfast.\""], result.Results[5].Answers);

        // 聽力填空：不分大小寫、忽略標點與多餘空白
        var gap = await ExerciseAsync(a, id, "listening-gap");
        string[] typed = ["CALLED", "COVERED", "IS", "LENT", "WAS", "WHISPERED", "CAME", "WAS", "MEASURED", "WERE", "SPOKE", "wrong"];
        var gaps = await SubmitOkAsync(a, gap.Id, typed);
        Assert.Equal(11, gaps.CorrectCount);
        Assert.False(gaps.Results[11].Correct);
        Assert.Equal(["would"], gaps.Results[11].Answers);

        var mistakes = await MistakesAsync(a);
        Assert.Equal(["listening-choice", "listening-gap"], mistakes.Select(m => m.Kind).Order());
        Assert.Empty(await MistakesAsync(b));

        // 回來看得到最近一次的作答
        var attempts = (await a.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts;
        Assert.Equal("a purple umbrella", attempts.Single(x => x.ExerciseId == choice.Id).Results[5].Response);
        Assert.Empty((await b.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
    }

    [Fact]
    public async Task 對應不到答案的題目寫進同步紀錄_批改時標示此題沒有答案()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", Garden + ".html");
        // 原站內容對不上：片語配對第 9 題在課文中接不上任何片語；PDF 的同義字配對答案找不到（主課程頁多出一題）
        var html = File.ReadAllText(file)
            .Replace("<li>The garden </li>", "<li>make a cup of </li>")
            .Replace("<li><strong>warm</strong></li>", "<li><strong>warm</strong></li><li><strong>extra</strong></li>");
        _factory.Origin.Override(Garden + ".html", html);
        using var a = await MemberAsync();

        var run = await SyncAsync();
        Assert.Equal("CompletedWithErrors", run.Status);
        Assert.All(run.Failures, f => Assert.Equal(Garden + ".html", f.Item));
        Assert.Equal(
            new[]
            {
                "此題沒有答案：同義字配對：主課程頁有 11 題，PDF 的「SYNONYM MATCH」答案有 10 個，對不上",
                "此題沒有答案：片語配對第 9 題「make a cup of」：課文中找不到可以接上的片語",
            }.Order(StringComparer.Ordinal),
            run.Failures.Select(f => f.Reason).Order(StringComparer.Ordinal));

        var id = await GardenIdAsync(a);
        // 整個練習都沒有答案：標示「此題沒有答案」，不能對答案
        var synonym = await ExerciseAsync(a, id, "synonym-match");
        Assert.False(synonym.HasAnswers);
        Assert.Contains("SYNONYM MATCH", synonym.AnswerProblem);
        var refused = await a.PostAsJsonAsync($"/api/me/exercises/{synonym.Id}/attempts",
            new SubmitAttemptRequest([.. synonym.Questions.Select(_ => (string?)"")]), Ct);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("此題沒有答案", (await refused.Content.ReadFromJsonAsync<ApiError>(Ct))!.Message);

        // 只有一題沒有答案：照常作答，那一題批改時不算對也不算錯、不進錯題
        var phrase = await ExerciseAsync(a, id, "phrase-match");
        Assert.True(phrase.HasAnswers);
        Assert.Contains("make a cup of", phrase.AnswerProblem);
        var result = await SubmitOkAsync(a, phrase.Id, phrase.Questions.Select(_ => "plans"));
        Assert.Null(result.Results[8].Correct);
        Assert.Empty(result.Results[8].Answers);
        Assert.DoesNotContain(await MistakesAsync(a), m => m.Position == 8);

        // 對應失敗不是同步失敗：下次同步不重試、不重複記錄
        var again = await SyncAsync();
        Assert.Equal("Succeeded", again.Status);
        Assert.Empty(again.Failures);
    }

    [Fact]
    public async Task PDF_只存本機作解析用_API_與站台沒有下載_PDF_的入口()
    {
        await SyncAsync();
        // PDF 已下載到本機（解析用）
        Assert.True(File.Exists(Path.Combine(_factory.MediaPath, "source", Garden + ".pdf")));

        using var client = await _factory.CreateMemberClientAsync();
        var id = await GardenIdAsync(client);
        string[] candidates =
        [
            $"/api/lessons/{id}/pdf", $"/api/lessons/{id}/media/pdf", $"/api/lessons/{id}/files/{Garden}.pdf",
            $"/{Garden}.pdf", $"/source/{Garden}.pdf", $"/media/source/{Garden}.pdf", $"/data/media/source/{Garden}.pdf",
        ];
        foreach (var path in candidates)
        {
            using var response = await client.GetAsync(path, Ct);
            Assert.NotEqual("application/pdf", response.Content.Headers.ContentType?.MediaType);
            var body = await response.Content.ReadAsByteArrayAsync(Ct);
            Assert.False(body.AsSpan().StartsWith("%PDF"u8), path);
        }

        // 路由表沒有任何和 PDF 相關的端點；課程與練習的 API 也不會給 PDF 的位址
        var routes = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText ?? string.Empty);
        Assert.DoesNotContain(routes, r => r.Contains("pdf", StringComparison.OrdinalIgnoreCase));
        foreach (var api in new[] { "/api/lessons", $"/api/lessons/{id}", $"/api/lessons/{id}/exercises", $"/api/lessons/{id}/audio" })
        {
            Assert.DoesNotContain(".pdf", await client.GetStringAsync(api, Ct), StringComparison.OrdinalIgnoreCase);
        }
    }
}
