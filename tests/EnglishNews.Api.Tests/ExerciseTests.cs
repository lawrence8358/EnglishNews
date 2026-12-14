using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 練習題主幹的整合測試：管理員觸發同步（假原站讀 repo 的虛構樣本）→ 呼叫題目、提交作答、錯題 API。
/// 動詞時態填空的答案在原站頁內的 JS 陣列，題目 API 不可洩漏；作答與錯題依成員分開保存。
/// </summary>
public sealed class ExerciseTests : IDisposable
{
    private const string Garden = "2612/261210-cloudberry-garden";
    private const string Fox = "2612/261207-clockwork-fox";

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
            Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
        ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    private static readonly string[] GardenAnswers =
        ["called", "covered", "is", "lent"];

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

    private static async Task<int> LessonIdAsync(HttpClient client, string slug) =>
        (await LessonsAsync(client)).Single(l => l.Slug == slug).Id;

    private static async Task<LessonExercisesResponse> ExercisesAsync(HttpClient client, int lessonId) =>
        (await client.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lessonId}/exercises", Ct))!;

    private static async Task<ExerciseResponse> VerbTenseAsync(HttpClient client, int lessonId) =>
        (await ExercisesAsync(client, lessonId)).Exercises.Single(e => e.Kind == "verb-tense");

    private static Task<HttpResponseMessage> SubmitAsync(HttpClient client, int exerciseId, IEnumerable<string?> responses) =>
        client.PostAsJsonAsync($"/api/me/exercises/{exerciseId}/attempts", new SubmitAttemptRequest([.. responses]), Ct);

    private static async Task<AttemptResponse> SubmitOkAsync(HttpClient client, int exerciseId, IEnumerable<string?> responses)
    {
        var response = await SubmitAsync(client, exerciseId, responses);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AttemptResponse>(Ct))!;
    }

    private static async Task<List<MistakeResponse>> MistakesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!;

    [Fact]
    public async Task 完成錯題複習才納入加權統計_以伺服器批改結果計分且依成員隔離()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsync();
        var exercise = await VerbTenseAsync(a, await LessonIdAsync(a, "cloudberry-garden"));
        await SubmitOkAsync(a, exercise.Id, new string[exercise.Questions.Count]);
        var mistakes = await MistakesAsync(a);
        async Task<MistakePracticeResponse> Practice(MistakeResponse mistake, string answer)
        {
            var response = await a.PostAsJsonAsync($"/api/me/mistakes/{mistake.QuestionId}/practice", new MistakePracticeRequest(answer), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<MistakePracticeResponse>(Ct))!;
        }
        async Task<LearningStatsResponse> Stats(HttpClient client) => (await client.GetFromJsonAsync<LearningStatsResponse>("/api/me/stats", Ct))!;
        var right = await Practice(mistakes[0], mistakes[0].Answers[0]);
        var wrong = await Practice(mistakes[1], "wrong");
        // 已批改但未完成本輪，不先增加統計；前端不能宣告自己的分數。
        Assert.Equal(0, (await Stats(a)).OverallAccuracy);
        var round = new CompleteMistakeReviewRequest([right.ReviewToken, wrong.ReviewToken]);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/me/mistakes/reviews", round, Ct)).StatusCode);
        Assert.Null((await Stats(b)).OverallAccuracy);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/me/mistakes/reviews", new CompleteMistakeReviewRequest([right.ReviewToken + "x"]), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/me/mistakes/reviews", new CompleteMistakeReviewRequest([right.ReviewToken, right.ReviewToken]), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsJsonAsync("/api/me/mistakes/reviews", round, Ct)).StatusCode);
        var stats = await Stats(a);
        Assert.Equal(Math.Round(100d / (exercise.Questions.Count + 2), 1), stats.OverallAccuracy);
        Assert.Equal(stats.OverallAccuracy, stats.RecentAccuracy);
        Assert.Equal(1, stats.StreakDays);
        Assert.Equal(0, stats.CompletedLessons);
        // 第二輪練熟移出的題目仍可計入該輪的統計。
        var mastered = await Practice(mistakes[0], mistakes[0].Answers[0]);
        Assert.True(mastered.Removed);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsJsonAsync("/api/me/mistakes/reviews", new CompleteMistakeReviewRequest([mastered.ReviewToken]), Ct)).StatusCode);
        Assert.Equal(Math.Round(200d / (exercise.Questions.Count + 3), 1), (await Stats(a)).OverallAccuracy);
        Assert.Equal(HttpStatusCode.NoContent, (await b.PostAsJsonAsync("/api/me/mistakes/reviews", new CompleteMistakeReviewRequest([]), Ct)).StatusCode);
        Assert.Equal(0, (await Stats(b)).StreakDays);
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/me/mistakes/reviews", round, Ct)).StatusCode);
    }

    [Fact]
    public async Task 錯題重練連對達門檻才移出_錯答及一般練習錯答歸零_依成員隔離()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsync();
        var lessonId = await LessonIdAsync(a, "cloudberry-garden");
        var exercise = await VerbTenseAsync(a, lessonId);
        await SubmitOkAsync(a, exercise.Id, new string[exercise.Questions.Count]);
        await SubmitOkAsync(b, exercise.Id, new string[exercise.Questions.Count]);
        var question = (await MistakesAsync(a)).Single(m => m.Position == 0);
        var path = $"/api/me/mistakes/{question.QuestionId}/practice";
        Assert.DoesNotContain("\"answers\"", await a.GetStringAsync(path, Ct));
        Assert.Equal(2, (await a.GetFromJsonAsync<MistakeSettingsResponse>("/api/me/mistakes/settings", Ct))!.RequiredCorrect);
        async Task<MistakePracticeResponse> Practice(string answer)
        {
            var response = await a.PostAsJsonAsync(path, new MistakePracticeRequest(answer), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<MistakePracticeResponse>(Ct))!;
        }
        var first = await Practice("Called");
        Assert.True(first.Result.Correct);
        Assert.Equal(1, first.ConsecutiveCorrect);
        Assert.False(first.Removed);
        Assert.Equal(0, (await MistakesAsync(b)).Single(m => m.QuestionId == question.QuestionId).ConsecutiveCorrect);
        Assert.Equal(0, (await Practice("wrong")).ConsecutiveCorrect);
        Assert.Equal(1, (await Practice("called")).ConsecutiveCorrect);
        await SubmitOkAsync(a, exercise.Id, new string[exercise.Questions.Count]);
        Assert.Equal(0, (await MistakesAsync(a)).Single(m => m.QuestionId == question.QuestionId).ConsecutiveCorrect);
        Assert.False((await Practice("called")).Removed);
        Assert.True((await Practice("called")).Removed);
        Assert.DoesNotContain(await MistakesAsync(a), m => m.QuestionId == question.QuestionId);
        Assert.Contains(await MistakesAsync(b), m => m.QuestionId == question.QuestionId);
        Assert.Equal(exercise.Questions.Count - 1, (await MistakesAsync(a)).Count);
        Assert.Equal(HttpStatusCode.NotFound, (await a.PostAsJsonAsync(path, new MistakePracticeRequest("called"), Ct)).StatusCode);
        using var other = await MemberAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(path, new MistakePracticeRequest("called"), Ct)).StatusCode);
    }

    [Fact]
    public async Task 錯題可依課程題型篩選_門檻可設定且依成員保存_驗證輸入及身分()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var exercises = (await ExercisesAsync(a, id)).Exercises.Where(e => e.HasAnswers).Take(2).ToList();
        foreach (var e in exercises) await SubmitOkAsync(a, e.Id, new string[e.Questions.Count]);
        var fox = await VerbTenseAsync(a, await LessonIdAsync(a, "clockwork-fox"));
        await SubmitOkAsync(a, fox.Id, new string[fox.Questions.Count]);
        var selected = exercises[0];
        var rows = (await a.GetFromJsonAsync<List<MistakeResponse>>($"/api/me/mistakes?lessonId={id}&kind={selected.Kind}", Ct))!;
        Assert.Equal(selected.Questions.Count, rows.Count);
        Assert.All(rows, m => { Assert.Equal(id, m.LessonId); Assert.Equal(selected.Kind, m.Kind); });
        Assert.Empty((await a.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes?kind=unknown", Ct))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync("/api/me/mistakes/settings", new MistakeSettingsResponse(0), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync("/api/me/mistakes/settings", new MistakeSettingsResponse(11), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/me/mistakes/settings", new MistakeSettingsResponse(1), Ct)).StatusCode);
        Assert.Equal(2, (await b.GetFromJsonAsync<MistakeSettingsResponse>("/api/me/mistakes/settings", Ct))!.RequiredCorrect);
        var path = $"/api/me/mistakes/{rows[0].QuestionId}/practice";
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync(path, new MistakePracticeRequest(new string('x', 10001)), Ct)).StatusCode);
        var result = (await (await a.PostAsJsonAsync(path, new MistakePracticeRequest(rows[0].Answers[0]), Ct)).Content.ReadFromJsonAsync<MistakePracticeResponse>(Ct))!;
        Assert.True(result.Removed);
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/mistakes", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(path, new MistakePracticeRequest("x"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync("/api/me/mistakes/settings", new MistakeSettingsResponse(1), Ct)).StatusCode);
    }

    private static async Task<PersonalLessonResponse> ListedAsync(HttpClient client, int lessonId) =>
        (await client.GetFromJsonAsync<List<PersonalLessonResponse>>("/api/me/lessons", Ct))!.Single(l => l.Id == lessonId);

    [Fact]
    public async Task 同步後題目_API_有課文與原形動詞但不洩漏答案()
    {
        Assert.Equal("Succeeded", (await SyncAsync()).Status);
        using var anonymous = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(anonymous, "clockwork-fox");

        var raw = await anonymous.GetStringAsync($"/api/lessons/{id}/exercises", Ct);
        Assert.DoesNotContain("\"answers\"", raw);

        var all = await ExercisesAsync(anonymous, id);
        Assert.Equal("Ready", all.Status);
        Assert.Null(all.Error);
        var exercise = all.Exercises.Single(e => e.Kind == "verb-tense");
        // 填空題的答案（uncovered、woke）不在題目裡
        var verbTense = System.Text.Json.JsonSerializer.Serialize(exercise);
        Assert.DoesNotContain("uncovered", verbTense);
        Assert.DoesNotContain("woke", verbTense);
        Assert.Equal("verb-tense", exercise.Kind);
        Assert.True(exercise.HasAnswers);
        Assert.Equal(20, exercise.Questions.Count);
        Assert.Equal("A clockwork fox has ", exercise.Questions[0].Prompt);
        Assert.Equal("uncover", exercise.Questions[0].Hint);
        Assert.Equal(20, exercise.WordBank.Count);
        Assert.EndsWith("a delicious discovery.", exercise.Ending);
        Assert.Equal(1, _factory.Origin.CountRequests(Fox + "-grammar.html"));

        // 原始 HTML 保存在本機，供重新解析
        Assert.True(File.Exists(Path.Combine(_factory.MediaPath, "raw", Fox.Replace('/', Path.DirectorySeparatorChar) + "-grammar.html")));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/lessons/99999/exercises", Ct)).StatusCode);
    }

    [Fact]
    public async Task 提交作答後才回傳每題對錯與正確答案_答錯的題目成為該成員的錯題()
    {
        using var a = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var exercise = await VerbTenseAsync(a, id);

        // 前 4 題：對、大小寫與空白不同也算對、錯、沒作答；其餘留空
        var responses = new string?[exercise.Questions.Count];
        responses[0] = "called";
        responses[1] = "  Covered ";
        responses[2] = "was";
        responses[3] = null;
        var result = await SubmitOkAsync(a, exercise.Id, responses);

        Assert.Equal(exercise.Id, result.ExerciseId);
        Assert.Equal(20, result.QuestionCount);
        Assert.Equal(2, result.CorrectCount);
        Assert.Equal([true, true, false, false], result.Results.Take(4).Select(r => r.Correct));
        Assert.Equal(GardenAnswers, result.Results.Take(4).Select(r => Assert.Single(r.Answers)));
        Assert.Equal("was", result.Results[2].Response);
        Assert.Equal("", result.Results[3].Response);

        // 答錯（含沒作答）的 18 題成為 A 的錯題，附正確答案與題目
        var mistakes = await MistakesAsync(a);
        Assert.Equal(18, mistakes.Count);
        var isWrong = Assert.Single(mistakes, m => m.Position == 2);
        Assert.Equal("was", isWrong.LastResponse);
        Assert.Equal(["is"], isWrong.Answers);
        Assert.Equal("be", isWrong.Hint);
        Assert.Equal(id, isWrong.LessonId);
        Assert.Equal("verb-tense", isWrong.Kind);
        Assert.Equal(1, isWrong.WrongCount);
        Assert.DoesNotContain(mistakes, m => m.Position is 0 or 1);

        // 再錯一次：同一題不重複，只累加次數
        responses[2] = "are";
        await SubmitOkAsync(a, exercise.Id, responses);
        mistakes = await MistakesAsync(a);
        Assert.Equal(18, mistakes.Count);
        Assert.Equal(2, mistakes.Single(m => m.Position == 2).WrongCount);
        Assert.Equal("are", mistakes.Single(m => m.Position == 2).LastResponse);
    }

    [Fact]
    public async Task 成員_B_的作答不影響成員_A_的錯題_結果與進度()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var exercise = await VerbTenseAsync(a, id);
        var count = exercise.Questions.Count;

        var aResponses = Enumerable.Repeat("x", count).ToArray();
        aResponses[0] = "called";
        await SubmitOkAsync(a, exercise.Id, aResponses);

        // B 全部答對：B 沒有錯題；A 的錯題、最近結果與進度不變
        var bResult = await SubmitOkAsync(b, exercise.Id, await AllCorrectAsync(id, exercise.Id));
        Assert.Equal(count, bResult.CorrectCount);
        Assert.Empty(await MistakesAsync(b));
        Assert.Equal(count - 1, (await MistakesAsync(a)).Count);

        var aLatest = Assert.Single((await a.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
        Assert.Equal(1, aLatest.CorrectCount);
        var bLatest = Assert.Single((await b.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
        Assert.Equal(count, bLatest.CorrectCount);
    }

    /// <summary>先以一位新成員交白卷，從批改結果取得正確答案（測試不另外解析樣本）。</summary>
    private async Task<string[]> AllCorrectAsync(int lessonId, int exerciseId)
    {
        using var probe = await MemberAsync();
        var exercise = await VerbTenseAsync(probe, lessonId);
        var blank = await SubmitOkAsync(probe, exerciseId, new string[exercise.Questions.Count]);
        return [.. blank.Results.Select(r => r.Answers[0])];
    }

    [Fact]
    public async Task 離開再回來看得到上次作答結果_課程清單進度依練習完成度計算()
    {
        using var a = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var exercise = await VerbTenseAsync(a, id);

        // 還沒作答：沒有上次結果、進度 0、在「還沒做完」裡
        Assert.Empty((await a.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
        Assert.Equal(0, (await ListedAsync(a, id)).Progress);

        var first = Enumerable.Repeat("x", exercise.Questions.Count).ToArray();
        await SubmitOkAsync(a, exercise.Id, first);
        var second = (string[])first.Clone();
        second[0] = "called";
        await SubmitOkAsync(a, exercise.Id, second);

        // 新的瀏覽器（同一位成員重新進入）：看得到最近一次的作答與對錯
        using var again = _factory.CreateClient();
        var members = await again.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct);
        var me = await a.GetFromJsonAsync<MemberDto>("/api/me", Ct);
        Assert.Contains(members!, m => m.Id == me!.Id);
        Assert.Equal(HttpStatusCode.OK, (await MemberTestHost.SignInAsync(again, me!.Id, "1234")).StatusCode);
        var latest = Assert.Single((await again.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
        Assert.Equal(exercise.Id, latest.ExerciseId);
        Assert.Equal(1, latest.CorrectCount);
        Assert.Equal("called", latest.Results[0].Response);
        Assert.True(latest.Results[0].Correct);
        Assert.Equal(["covered"], latest.Results[1].Answers);

        // 已完成一種練習：進度依課程可批改練習數計算；其他成員仍是 0
        var total = (await ExercisesAsync(again, id)).Exercises.Count(e => e.HasAnswers);
        Assert.Equal((int)Math.Round(100d / total), (await ListedAsync(again, id)).Progress);
        var unfinished = await again.GetFromJsonAsync<List<PersonalLessonResponse>>("/api/me/lessons?unfinished=true", Ct);
        Assert.Contains(unfinished!, l => l.Id == id);
        using var other = await MemberAsync();
        Assert.Equal(0, (await ListedAsync(other, id)).Progress);
        Assert.Contains((await other.GetFromJsonAsync<List<PersonalLessonResponse>>("/api/me/lessons?unfinished=true", Ct))!, l => l.Id == id);
    }

    [Fact]
    public async Task 解析不到答案的練習標示沒有答案_不能對答案也不計入進度()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", Garden + "-grammar.html");
        var withoutAnswers = System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(file), @"I\[\d+\]\[1\]\[\d+\]\[0\] = '[^']*';", string.Empty);
        _factory.Origin.Override(Garden + "-grammar.html", withoutAnswers);
        using var a = await MemberAsync();
        Assert.Equal("Succeeded", (await SyncAsync()).Status);
        var id = await LessonIdAsync(a, "cloudberry-garden");

        var exercise = await VerbTenseAsync(a, id);
        Assert.False(exercise.HasAnswers);
        Assert.Equal(20, exercise.Questions.Count);
        var response = await SubmitAsync(a, exercise.Id, new string[20]);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiError>(Ct);
        Assert.Equal("no_answers", error!.Code);
        Assert.Contains("此題沒有答案", error.Message);
        Assert.Equal(0, (await ListedAsync(a, id)).Progress);
        Assert.Empty(await MistakesAsync(a));
    }

    [Fact]
    public async Task 原站沒有練習頁的課沒有練習_練習頁暫時失敗時記入同步紀錄並在下次同步補抓()
    {
        _factory.Origin.FailNext(Garden + "-grammar.html", 100);
        using var a = await MemberAsync();
        var first = await SyncAsync();
        Assert.Equal("CompletedWithErrors", first.Status);
        var failure = Assert.Single(first.Failures);
        Assert.Equal(Garden + ".html", failure.Item);
        Assert.Contains("grammar", failure.Reason);

        var id = await LessonIdAsync(a, "cloudberry-garden");
        var failed = await ExercisesAsync(a, id);
        Assert.Equal("Failed", failed.Status);
        Assert.Contains("503", failed.Error);
        Assert.DoesNotContain(failed.Exercises, e => e.Kind == "verb-tense");
        // 課文不受影響
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/api/lessons/{id}/levels/3", Ct)).StatusCode);

        // 舊的樣本課（sync-origin）原站沒有練習頁：沒有練習，但不算失敗
        var pizza = await LessonIdAsync(a, "starlight-soup");
        var none = await ExercisesAsync(a, pizza);
        Assert.Equal("Ready", none.Status);
        Assert.Empty(none.Exercises);
        Assert.Equal(0, _factory.Origin.CountRequests("2611/261109-starlight-soup.pdf"));

        _factory.Origin.FailNext(Garden + "-grammar.html", 0);
        Assert.Equal("Succeeded", (await SyncAsync()).Status);
        Assert.Equal("Ready", (await ExercisesAsync(a, id)).Status);
        Assert.Single((await ExercisesAsync(a, id)).Exercises, e => e.Kind == "verb-tense");
        Assert.Equal(1, _factory.Origin.CountRequests(Garden + ".html"));
    }

    [Fact]
    public async Task 重新解析不連原站_題目沿用_成員的錯題與上次結果保留()
    {
        using var a = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var exercise = await VerbTenseAsync(a, id);
        await SubmitOkAsync(a, exercise.Id, new string[exercise.Questions.Count]);
        var before = await MistakesAsync(a);
        var requests = _factory.Origin.Requests.Count;

        using var admin = await _factory.CreateAdminClientAsync();
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/lessons/{id}/reparse", null, Ct)).StatusCode);

        Assert.Equal(requests, _factory.Origin.Requests.Count);
        var after = await VerbTenseAsync(a, id);
        Assert.Equal(exercise.Id, after.Id);
        Assert.Equal(exercise.Questions.Select(q => (q.Position, q.Prompt, q.Hint)), after.Questions.Select(q => (q.Position, q.Prompt, q.Hint)));
        Assert.Equal(before.Select(m => m.QuestionId), (await MistakesAsync(a)).Select(m => m.QuestionId));
        Assert.Single((await a.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
    }

    [Fact]
    public async Task 作答需要成員身分_題數不符與不存在的練習有明確狀態碼()
    {
        await SyncAsync();
        using var anonymous = _factory.CreateClient();
        using var reader = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(reader, "cloudberry-garden");
        var exercise = await VerbTenseAsync(reader, id);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SubmitAsync(anonymous, exercise.Id, new string[20])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/mistakes", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/me/lessons/{id}/exercises", Ct)).StatusCode);

        using var a = await MemberAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await SubmitAsync(a, exercise.Id, new string[3])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SubmitAsync(a, exercise.Id, Enumerable.Repeat(new string('a', 601), 20))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SubmitAsync(a, 99999, new string[20])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync("/api/me/lessons/99999/exercises", Ct)).StatusCode);
        Assert.Empty(await MistakesAsync(a));
    }
}
