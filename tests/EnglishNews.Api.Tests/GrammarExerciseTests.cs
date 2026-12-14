using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 文法分頁的冠詞、介系詞、重組句子（#11）整合測試：沿用練習題主幹，管理員觸發同步（假原站讀 repo 的虛構樣本）
/// → 題目 API（不含答案）→ 提交作答與批改 → 錯題依成員保存。
/// </summary>
public sealed class GrammarExerciseTests : IDisposable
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

    private static readonly string[] GardenArticles =
        ["the", "a", "the", "an", "The", "a", "an", "the", "a", "the", "an", "a", "the", "an", "a", "the", "a"];

    private static readonly string[] GardenPrepositions =
        ["on", "with", "under", "above", "beside", "behind", "in", "on", "under", "beside", "behind", "with", "above", "in", "under", "on", "beside"];

    private static readonly string[] GardenJumble =
    ["Mira grows warm moonflowers above the town.", "The beetle carries warm water for Mira.", "Paper fish sleep beneath a blue leaf.", "A brass frog sings beside the pond.", "The garden welcomes travellers with violet soup.", "A patient dragon measures the round pumpkins.", "The seed keepers gather beside the ladder.", "The birds watch the clouds above the garden.", "Mira wraps each seed box before sunset.", "Tomorrow the moonflowers will welcome a new guest."];

    private async Task<HttpClient> MemberAsync()
    {
        var client = _factory.CreateClient();
        var member = await MemberTestHost.CreateMemberAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await MemberTestHost.SignInAsync(client, member.Id, "1234")).StatusCode);
        return client;
    }

    private async Task SyncOkAsync()
    {
        using var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
    }

    private static async Task<int> LessonIdAsync(HttpClient client, string slug) =>
        (await LessonsAsync(client)).Single(l => l.Slug == slug).Id;

    private static async Task<ExerciseResponse> ExerciseAsync(HttpClient client, int lessonId, string kind) =>
        (await client.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lessonId}/exercises", Ct))!
            .Exercises.Single(e => e.Kind == kind);

    private static readonly string[] GrammarKinds = ["verb-tense", "articles", "prepositions", "jumble"];

    /// <summary>這一課的文法練習種類（課程還有選詞等其他練習，這裡只看文法的四種）。</summary>
    private static async Task<List<string>> GrammarKindsOfAsync(HttpClient client, int lessonId) =>
        [.. (await client.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lessonId}/exercises", Ct))!
            .Exercises.Select(e => e.Kind).Where(GrammarKinds.Contains)];

    private static async Task<AttemptResponse> SubmitOkAsync(HttpClient client, int exerciseId, IEnumerable<string?> responses)
    {
        var response = await client.PostAsJsonAsync($"/api/me/exercises/{exerciseId}/attempts", new SubmitAttemptRequest([.. responses]), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AttemptResponse>(Ct))!;
    }

    private static async Task<List<MistakeResponse>> MistakesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!;

    [Fact]
    public async Task 同步後文法有四種練習_題目_API_給選項與打亂的字詞但不洩漏答案()
    {
        await SyncOkAsync();
        using var anonymous = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(anonymous, "cloudberry-garden");

        var raw = await anonymous.GetStringAsync($"/api/lessons/{id}/exercises", Ct);
        Assert.DoesNotContain("\"answers\"", raw);

        var all = await anonymous.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{id}/exercises", Ct);
        Assert.Equal("Ready", all!.Status);
        Assert.Equal(GrammarKinds, all.Exercises.Select(e => e.Kind).Where(GrammarKinds.Contains));
        Assert.All(all.Exercises, e => Assert.True(e.HasAnswers));

        var articles = all.Exercises.Single(e => e.Kind == "articles");
        Assert.Equal(17, articles.Questions.Count);
        Assert.Equal("Mira watches ", articles.Questions[0].Prompt);
        Assert.All(articles.Questions, q => Assert.Equal(["a", "an", "the"], q.Options));
        Assert.All(articles.Questions, q => Assert.Null(q.Hint));
        Assert.StartsWith("moon. A beetle carries", articles.Questions[1].Prompt.TrimStart());

        var prepositions = all.Exercises.Single(e => e.Kind == "prepositions");
        Assert.Equal(17, prepositions.Questions.Count);
        Assert.All(prepositions.Questions, q => Assert.Equal(["above", "behind", "beside", "in", "on", "under", "with"], q.Options));

        var jumble = all.Exercises.Single(e => e.Kind == "jumble");
        Assert.Equal(10, jumble.Questions.Count);
        Assert.Equal("above moonflowers grows warm the town Mira .", jumble.Questions[0].Prompt);
        Assert.Equal(["above", "moonflowers", "grows", "warm", "the", "town", "Mira"], jumble.Questions[0].Options);
        Assert.Equal(".", jumble.Questions[0].Suffix);
        Assert.Equal(8, jumble.Questions[7].Options.Count);
        // 重組句子的答案是排好的整句，題目裡只有打亂的字詞
        var jumbleJson = System.Text.Json.JsonSerializer.Serialize(jumble);
        Assert.DoesNotContain("Mira grows warm moonflowers above the town", jumbleJson);
        Assert.DoesNotContain("The birds watch the clouds above the garden", jumbleJson);

        // 三種新練習頁各抓一次，原始 HTML 保存在本機供重新解析
        foreach (var suffix in new[] { "articles", "prepositions", "jumble" })
        {
            Assert.Equal(1, _factory.Origin.CountRequests($"{Garden}-{suffix}.html"));
            Assert.True(File.Exists(Path.Combine(_factory.MediaPath, "raw", Garden.Replace('/', Path.DirectorySeparatorChar) + $"-{suffix}.html")));
        }
    }

    [Fact]
    public async Task 冠詞練習作答後批改_不分大小寫_答錯與沒選的題目成為該成員的錯題()
    {
        using var a = await MemberAsync();
        await SyncOkAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var exercise = await ExerciseAsync(a, id, "articles");

        // 前 5 題：對、對（大寫小寫不同）、錯、沒選、對（答案本身是大寫 The）
        var responses = new string?[exercise.Questions.Count];
        responses[0] = "the";
        responses[1] = "A";
        responses[2] = "a";
        responses[3] = "";
        responses[4] = "the";
        var result = await SubmitOkAsync(a, exercise.Id, responses);

        Assert.Equal(exercise.Id, result.ExerciseId);
        Assert.Equal(17, result.QuestionCount);
        Assert.Equal(3, result.CorrectCount);
        Assert.Equal([true, true, false, false, true], result.Results.Take(5).Select(r => r.Correct));
        Assert.Equal(GardenArticles.Take(5), result.Results.Take(5).Select(r => Assert.Single(r.Answers)));

        var mistakes = await MistakesAsync(a);
        Assert.Equal(14, mistakes.Count);
        Assert.All(mistakes, m => Assert.Equal("articles", m.Kind));
        var wrong = Assert.Single(mistakes, m => m.Position == 2);
        Assert.Equal("a", wrong.LastResponse);
        Assert.Equal(["the"], wrong.Answers);
        Assert.Equal(id, wrong.LessonId);
        Assert.DoesNotContain(mistakes, m => m.Position is 0 or 1 or 4);
    }

    [Fact]
    public async Task 介系詞練習全部答對沒有錯題_答錯的題目附正確答案()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncOkAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var exercise = await ExerciseAsync(a, id, "prepositions");

        var perfect = await SubmitOkAsync(a, exercise.Id, GardenPrepositions);
        Assert.Equal(17, perfect.CorrectCount);
        Assert.Empty(await MistakesAsync(a));

        var half = GardenPrepositions.Select((p, i) => i % 2 == 0 ? p : "on").ToArray();
        var result = await SubmitOkAsync(b, exercise.Id, half);
        // 奇數位置填 on：答案本來就是 on 的（位置 12、15）剛好答對
        var expectedWrong = Enumerable.Range(0, 17).Where(i => i % 2 == 1 && GardenPrepositions[i] != "on").ToList();
        Assert.Equal(17 - expectedWrong.Count, result.CorrectCount);
        var mistakes = await MistakesAsync(b);
        Assert.Equal(expectedWrong, mistakes.Select(m => m.Position).Order());
        Assert.All(mistakes, m => Assert.Equal("prepositions", m.Kind));
        Assert.Equal("on", mistakes.First().LastResponse);
        Assert.Equal(GardenPrepositions[mistakes.First().Position], Assert.Single(mistakes.First().Answers));

        // A 全對的結果與空白錯題不受 B 影響
        Assert.Empty(await MistakesAsync(a));
    }

    [Fact]
    public async Task 重組句子依字詞順序批改_不分大小寫_標點前有沒有空白都一樣()
    {
        using var a = await MemberAsync();
        await SyncOkAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var exercise = await ExerciseAsync(a, id, "jumble");

        var responses = new string?[10];
        responses[0] = "Mira grows warm moonflowers above the town .";   // 標點前有空白
        responses[1] = "the beetle carries warm water for mira.";        // 全小寫
        responses[2] = "Paper fish beneath sleep a blue leaf.";               // 順序錯
        responses[3] = "  A   brass frog sings beside the pond.  ";        // 多餘空白
        responses[4] = null;                                                    // 沒排
        responses[5] = "A patient dragon measures the round pumpkins";         // 少了句尾標點
        responses[6] = GardenJumble[6];
        responses[7] = "The birds watch the clouds above the garden.";
        responses[8] = GardenJumble[8];
        responses[9] = GardenJumble[9];
        var result = await SubmitOkAsync(a, exercise.Id, responses);

        Assert.Equal(10, result.QuestionCount);
        Assert.Equal([true, true, false, true, false, false, true, true, true, true], result.Results.Select(r => r.Correct));
        Assert.Equal(7, result.CorrectCount);
        Assert.Equal(GardenJumble, result.Results.Select(r => Assert.Single(r.Answers)));

        var mistakes = await MistakesAsync(a);
        Assert.Equal([2, 4, 5], mistakes.Select(m => m.Position).Order());
        Assert.All(mistakes, m => Assert.Equal("jumble", m.Kind));
        var wrong = mistakes.Single(m => m.Position == 2);
        Assert.Equal("Paper fish beneath sleep a blue leaf.", wrong.LastResponse);
        Assert.Equal(["Paper fish sleep beneath a blue leaf."], wrong.Answers);
        Assert.Equal("a beneath blue fish leaf Paper sleep .", wrong.Prompt);
    }

    [Fact]
    public async Task 成員_B_的文法作答不影響成員_A_的錯題與結果_課程進度依四種練習計算()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncOkAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var articles = await ExerciseAsync(a, id, "articles");
        var prepositions = await ExerciseAsync(a, id, "prepositions");
        var jumble = await ExerciseAsync(a, id, "jumble");
        var verbTense = await ExerciseAsync(a, id, "verb-tense");

        static async Task<int> ProgressAsync(HttpClient c, int lessonId) =>
            (await c.GetFromJsonAsync<List<PersonalLessonResponse>>("/api/me/lessons", Ct))!.Single(l => l.Id == lessonId).Progress;

        // 進度依這一課所有可批改練習（文法四種加選詞）計算：每交過一種作答就多一份
        var all = (await a.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{id}/exercises", Ct))!.Exercises.Where(e => e.HasAnswers).ToList();
        int Percent(int done) => (int)Math.Round(100d * done / all.Count);
        Assert.Equal(0, await ProgressAsync(a, id));
        await SubmitOkAsync(a, articles.Id, new string[17]);
        Assert.Equal(Percent(1), await ProgressAsync(a, id));
        await SubmitOkAsync(a, prepositions.Id, new string[17]);
        await SubmitOkAsync(a, jumble.Id, new string[10]);
        Assert.Equal(Percent(3), await ProgressAsync(a, id));
        await SubmitOkAsync(a, verbTense.Id, new string[20]);
        Assert.Equal(Percent(4), await ProgressAsync(a, id));

        // B 的進度與錯題不受 A 影響；B 答對冠詞後 A 的最近結果仍是自己的
        Assert.Equal(0, await ProgressAsync(b, id));
        Assert.Empty(await MistakesAsync(b));
        await SubmitOkAsync(b, articles.Id, GardenArticles);
        Assert.Empty(await MistakesAsync(b));
        Assert.Equal(17 + 17 + 10 + 20, (await MistakesAsync(a)).Count(m => GrammarKinds.Contains(m.Kind)));

        var latestA = (await a.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts;
        Assert.Equal(4, latestA.Count);
        Assert.Equal(GrammarKinds.Order(), latestA.Select(x => all.Single(e => e.Id == x.ExerciseId).Kind).Order());
        Assert.Equal(0, latestA.Single(x => x.ExerciseId == articles.Id).CorrectCount);
        var latestB = Assert.Single((await b.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
        Assert.Equal(17, latestB.CorrectCount);
    }

    [Fact]
    public async Task 練習頁沒有答案時標示沒有答案_不能對答案也不計入進度()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", Garden + "-jumble.html");
        _factory.Origin.Override(Garden + "-jumble.html", System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(file), @"I\[\d+\]\[1\]\[\d+\]\[0\] = '[^']*';", string.Empty));
        using var a = await MemberAsync();
        await SyncOkAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");

        var jumble = await ExerciseAsync(a, id, "jumble");
        Assert.False(jumble.HasAnswers);
        Assert.Equal(10, jumble.Questions.Count);
        var response = await a.PostAsJsonAsync($"/api/me/exercises/{jumble.Id}/attempts", new SubmitAttemptRequest([.. new string[10]]), Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("no_answers", (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);

        // 其他練習仍可作答；沒有答案的練習不計入進度的分母
        Assert.True((await ExerciseAsync(a, id, "articles")).HasAnswers);
        await SubmitOkAsync(a, (await ExerciseAsync(a, id, "articles")).Id, GardenArticles);
        var countable = (await a.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{id}/exercises", Ct))!.Exercises.Count(e => e.HasAnswers);
        var progress = (await a.GetFromJsonAsync<List<PersonalLessonResponse>>("/api/me/lessons", Ct))!.Single(l => l.Id == id).Progress;
        Assert.Equal((int)Math.Round(100d / countable), progress);
    }

    [Fact]
    public async Task 原站沒有某種練習頁時這一課就沒有那種練習_其他練習不受影響()
    {
        _factory.Origin.FailNext(Garden + "-prepositions.html", 100, HttpStatusCode.NotFound);
        using var a = await MemberAsync();
        await SyncOkAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");

        var all = (await a.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{id}/exercises", Ct))!;
        Assert.Equal("Ready", all.Status);
        Assert.Equal(["verb-tense", "articles", "jumble"], all.Exercises.Select(e => e.Kind).Where(GrammarKinds.Contains));
    }
}
