using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 拼字與聽寫（#13）的整合測試：管理員觸發同步（假原站讀 repo 的虛構樣本）→ 題目、音檔、提示、提交作答與錯題 API。
/// 聽寫與去掉字母還原是整句作答（忽略標點與大小寫、標出錯字），聽音拼字是單字填空；三種都走練習題主幹的批改與錯題收集。
/// </summary>
public sealed class DictationSpellingTests : IDisposable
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

    private static readonly string[] GardenSentences =
    [
        "A rooftop greenhouse was described in the town journal.",
        "The beetle carried a blue watering can.",
        "Mira counted seven sleepy seeds.",
        "A brass ladder reached the cloud.",
        "Paper fish rested in the pond.",
        "The frog played a brass flute.",
        "Wooden birds watched the parade.",
        "A dragon weighed the pumpkins.",
        "The moonflowers opened after breakfast.",
        "A warm blanket covered every seed box.",
    ];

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

    private static async Task<ExerciseResponse> ExerciseAsync(HttpClient client, int lessonId, string kind) =>
        (await ExercisesAsync(client, lessonId)).Exercises.Single(e => e.Kind == kind);

    private static async Task<AttemptResponse> SubmitOkAsync(HttpClient client, ExerciseResponse exercise, IEnumerable<string?> responses)
    {
        var response = await client.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts", new SubmitAttemptRequest([.. responses]), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AttemptResponse>(Ct))!;
    }

    private static async Task<List<MistakeResponse>> MistakesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!;

    /// <summary>第 position 句聽寫的作答：其他句留空。</summary>
    private static string?[] Dictation(ExerciseResponse exercise, int position, string response)
    {
        var all = new string?[exercise.Questions.Count];
        all[position] = response;
        return all;
    }

    [Fact]
    public async Task 同步後三種練習的題目與音檔連結都有_題目_API_不洩漏答案()
    {
        Assert.Equal("Succeeded", (await SyncAsync()).Status);
        using var anonymous = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(anonymous, "cloudberry-garden");

        // 題目 API 不含答案，也不含原站網址（音檔連結是本站的位址）
        var raw = await anonymous.GetStringAsync($"/api/lessons/{id}/exercises", Ct);
        Assert.DoesNotContain("\"answers\"", raw);
        Assert.DoesNotContain("breakingnewsenglish", raw);
        Assert.DoesNotContain("http", raw);

        var all = await ExercisesAsync(anonymous, id);
        Assert.Equal("Ready", all.Status);
        Assert.Equal(["dictation", "spelling", "no-letters"], all.Exercises.Select(e => e.Kind).Where(k => k is "dictation" or "spelling" or "no-letters"));
        Assert.Contains(all.Exercises, e => e.Kind == "verb-tense");

        var dictation = all.Exercises.Single(e => e.Kind == "dictation");
        Assert.True(dictation.HasAnswers);
        Assert.Equal(10, dictation.Questions.Count);
        Assert.All(dictation.Questions, q =>
        {
            Assert.Equal("", q.Prompt);
            Assert.Equal($"/api/exercises/{dictation.Id}/questions/{q.Position}/audio", q.AudioUrl);
        });
        Assert.Null(dictation.AudioUrl);
        // 聽寫沒有題目文字：答案句只在批改後才出現
        var dictationJson = System.Text.Json.JsonSerializer.Serialize(dictation);
        Assert.DoesNotContain("musician", dictationJson);
        Assert.DoesNotContain("journal", dictationJson);

        var spelling = all.Exercises.Single(e => e.Kind == "spelling");
        Assert.Equal(12, spelling.Questions.Count);
        Assert.Equal("Write the word ", spelling.Questions[0].Prompt);
        Assert.Equal(" from the story.", spelling.Questions[5].After);
        Assert.Equal($"/api/exercises/{spelling.Id}/audio", spelling.AudioUrl);
        Assert.All(spelling.Questions, q => Assert.Null(q.AudioUrl));
        // 拼字題只有前後文字，要拼的字不在裡面
        var spellingText = string.Join(" ", spelling.Questions.Select(q => q.Prompt + q.After));
        Assert.DoesNotContain("journal", spellingText);
        Assert.DoesNotContain("musician", spellingText);

        // 去掉字母還原：題目只剩標點與字數（字母全是星號），作答時聽本課的聽力音檔
        var noLetters = all.Exercises.Single(e => e.Kind == "no-letters");
        Assert.True(noLetters.Questions.Count >= 10);
        // "A rooftop greenhouse has been called Cloudberry…"
        Assert.StartsWith("* ******* **********", noLetters.Questions[0].Prompt);
        Assert.All(noLetters.Questions, q => Assert.DoesNotContain(q.Prompt, c => char.IsLetterOrDigit(c)));
        Assert.EndsWith(".", noLetters.Questions[0].Prompt);

        // 原始 HTML 保存在本機，供重新解析：答案頁、有的單句聽寫頁、拼字頁與去掉字母還原頁
        foreach (var page in new[] { "-dictations", "-dictation-01", "-spelling", "-rb" })
        {
            Assert.True(File.Exists(Path.Combine(_factory.MediaPath, "raw", (Garden + page + ".html").Replace('/', Path.DirectorySeparatorChar))), page);
        }
        // 音檔都下載到本機（不外連原站）
        Assert.True(File.Exists(Path.Combine(_factory.MediaPath, "audio", "2612", "261210-cloudberry-garden-01.mp3")));
        Assert.True(File.Exists(Path.Combine(_factory.MediaPath, "audio", "2612", "261210-cloudberry-garden-10.mp3")));
        Assert.True(File.Exists(Path.Combine(_factory.MediaPath, "audio", "2612", "261210-cloudberry-garden-sp.mp3")));
        Assert.Equal(1, _factory.Origin.CountRequests(Garden + "-dictations.html"));
        Assert.Equal(1, _factory.Origin.CountRequests(Garden + "-01.mp3"));
    }

    [Fact]
    public async Task 單句音檔與拼字音檔以_Range_提供_沒有的音檔回_404()
    {
        await SyncAsync();
        using var client = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(client, "clockwork-fox");
        var dictation = await ExerciseAsync(client, id, "dictation");
        var spelling = await ExerciseAsync(client, id, "spelling");
        var silent = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "audio", "silence.mp3"), Ct);

        var full = await client.GetAsync(dictation.Questions[2].AudioUrl, Ct);
        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        Assert.Equal("audio/mpeg", full.Content.Headers.ContentType?.MediaType);
        Assert.Contains("bytes", full.Headers.AcceptRanges);
        Assert.Equal(silent, await full.Content.ReadAsByteArrayAsync(Ct));

        using var request = new HttpRequestMessage(HttpMethod.Get, spelling.AudioUrl);
        request.Headers.Range = new RangeHeaderValue(100, 199);
        var partial = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
        Assert.Equal(new ContentRangeHeaderValue(100, 199, silent.Length), partial.Content.Headers.ContentRange);
        Assert.Equal(silent[100..200], await partial.Content.ReadAsByteArrayAsync(Ct));

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/exercises/{dictation.Id}/audio", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/exercises/{dictation.Id}/questions/10/audio", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/exercises/{spelling.Id}/questions/0/audio", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/exercises/99999/audio", Ct)).StatusCode);
    }

    [Fact]
    public async Task 聽寫批改忽略標點與大小寫_全對算對()
    {
        using var a = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var dictation = await ExerciseAsync(a, id, "dictation");

        // 不打標點、全小寫、連字號用空白、多餘空白、彎引號：都算對
        var responses = GardenSentences.Select(s => s.ToLowerInvariant().Replace(".", "").Replace("-", " ").Replace("'", "’")).ToArray();
        responses[1] = "  The   BEETLE carried a blue watering can!  ";
        var result = await SubmitOkAsync(a, dictation, responses);

        Assert.Equal(10, result.CorrectCount);
        Assert.All(result.Results, r =>
        {
            Assert.True(r.Correct);
            Assert.All(r.Marks!, m => Assert.Equal("correct", m.Status));
        });
        Assert.Equal(GardenSentences, result.Results.Select(r => Assert.Single(r.Answers)));
        Assert.Empty(await MistakesAsync(a));
    }

    [Fact]
    public async Task 聽寫批改標出錯字的位置_拼錯_漏寫_多寫()
    {
        using var a = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var dictation = await ExerciseAsync(a, id, "dictation");

        // 第 2 句 "The beetle carried a blue watering can."
        var spelled = (await SubmitOkAsync(a, dictation, Dictation(dictation, 1, "the beetl carried a blue watering can"))).Results[1];
        Assert.False(spelled.Correct);
        Assert.Equal(
            ["correct:the", "wrong:beetl>beetle", "correct:carried", "correct:a", "correct:blue", "correct:watering", "correct:can"],
            spelled.Marks!.Select(Describe));

        var missing = (await SubmitOkAsync(a, dictation, Dictation(dictation, 1, "The beetle carried a watering can"))).Results[1];
        Assert.False(missing.Correct);
        Assert.Contains("missing:>blue", missing.Marks!.Select(Describe));
        Assert.Equal(1, missing.Marks!.Count(m => m.Status != "correct"));

        var extra = (await SubmitOkAsync(a, dictation, Dictation(dictation, 1, "The beetle carried a good blue watering can"))).Results[1];
        Assert.False(extra.Correct);
        Assert.Contains("extra:good", extra.Marks!.Select(Describe));
        Assert.Equal(1, extra.Marks!.Count(m => m.Status != "correct"));

        // 沒作答算錯、整句都是漏寫；其他九句也沒作答，一共十題錯題
        var blank = (await SubmitOkAsync(a, dictation, new string?[10])).Results[1];
        Assert.False(blank.Correct);
        Assert.All(blank.Marks!, m => Assert.Equal("missing", m.Status));
        Assert.Equal(10, (await MistakesAsync(a)).Count);
    }

    private static string Describe(WordMarkResponse m) => m.Status switch
    {
        "wrong" => $"wrong:{m.Text}>{m.Expected}",
        "missing" => $"missing:>{m.Expected}",
        _ => $"{m.Status}:{m.Text}",
    };

    [Fact]
    public async Task 提示依級數露出每個字的前幾個字母_最後一級是完整句子()
    {
        await SyncAsync();
        using var client = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(client, "cloudberry-garden");
        var dictation = await ExerciseAsync(client, id, "dictation");
        var url = $"/api/exercises/{dictation.Id}/questions/1/hint";

        var first = (await client.GetFromJsonAsync<HintResponse>(url, Ct))!;
        Assert.Equal(1, first.Level);
        Assert.Equal(8, first.MaxLevel); // choosing 的 8 個字母
        Assert.Equal("T__ b_____ c______ a b___ w_______ c__.", first.Text);

        var third = (await client.GetFromJsonAsync<HintResponse>(url + "?level=3", Ct))!;
        Assert.Equal("The bee___ car____ a blu_ wat_____ can.", third.Text);

        // 超過最大級數：就是完整句子；小於 1 當作 1
        var last = (await client.GetFromJsonAsync<HintResponse>(url + "?level=99", Ct))!;
        Assert.Equal(8, last.Level);
        Assert.Equal(GardenSentences[1], last.Text);
        Assert.Equal(1, (await client.GetFromJsonAsync<HintResponse>(url + "?level=-5", Ct))!.Level);

        // 拼字也可以要提示；動詞時態填空沒有提示；找不到的題目有明確狀態碼
        var spelling = await ExerciseAsync(client, id, "spelling");
        Assert.Equal("j______", (await client.GetFromJsonAsync<HintResponse>($"/api/exercises/{spelling.Id}/questions/0/hint", Ct))!.Text);
        var verbTense = await ExerciseAsync(client, id, "verb-tense");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/exercises/{verbTense.Id}/questions/0/hint", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/exercises/{dictation.Id}/questions/99/hint", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/exercises/99999/questions/0/hint", Ct)).StatusCode);
    }

    [Fact]
    public async Task 聽音拼字提交批改_答錯成為該成員的錯題()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var spelling = await ExerciseAsync(a, id, "spelling");

        // 對、大小寫與空白不同也算對、拼錯、沒作答
        var responses = new string?[12];
        responses[0] = "journal";
        responses[1] = "  Messenger ";
        responses[2] = "harves";
        var result = await SubmitOkAsync(a, spelling, responses);

        Assert.Equal(2, result.CorrectCount);
        Assert.Equal(12, result.QuestionCount);
        Assert.Equal([true, true, false, false], result.Results.Take(4).Select(r => r.Correct));
        Assert.Equal(["harvest"], result.Results[2].Answers);
        Assert.All(result.Results, r => Assert.Null(r.Marks));

        var mistakes = await MistakesAsync(a);
        Assert.Equal(10, mistakes.Count);
        var wrong = Assert.Single(mistakes, m => m.Position == 2);
        Assert.Equal("spelling", wrong.Kind);
        Assert.Equal("harves", wrong.LastResponse);
        Assert.Equal(["harvest"], wrong.Answers);
        Assert.Equal("Write the word ", wrong.Prompt);

        // 另一位成員不受影響
        Assert.Empty(await MistakesAsync(b));
        Assert.Empty((await b.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
    }

    [Fact]
    public async Task 去掉字母還原提交批改_逐字標示錯字_錯題依成員收集()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var noLetters = await ExerciseAsync(a, id, "no-letters");

        var responses = new string?[noLetters.Questions.Count];
        responses[0] = "a rooftop greenhouse has been called cloudberry by a warm town journal";
        responses[1] = "Its roof covered a tower of oak seed boxs.";
        var result = await SubmitOkAsync(a, noLetters, responses);

        Assert.Equal(1, result.CorrectCount);
        Assert.True(result.Results[0].Correct);
        Assert.False(result.Results[1].Correct);
        var wrong = Assert.Single(result.Results[1].Marks!, m => m.Status == "wrong");
        Assert.Equal("boxs", wrong.Text);
        Assert.Equal("boxes", wrong.Expected);

        var mistakes = await MistakesAsync(a);
        Assert.Equal(noLetters.Questions.Count - 1, mistakes.Count);
        Assert.All(mistakes, m => Assert.Equal("no-letters", m.Kind));
        Assert.Empty(await MistakesAsync(b));

        // 離開再回來：最近一次的作答與逐字標示仍在
        var latest = Assert.Single((await a.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{id}/exercises", Ct))!.Attempts);
        Assert.Equal("boxs", Assert.Single(latest.Results[1].Marks!, m => m.Status == "wrong").Text);
    }

    [Fact]
    public async Task 單句音檔下載失敗時題目照常保存_失敗原因記入同步紀錄並在下次同步補抓()
    {
        using var a = await MemberAsync();
        _factory.Origin.FailNext(Garden + "-03.mp3", 100);
        var first = await SyncAsync();
        Assert.Equal("CompletedWithErrors", first.Status);
        Assert.Contains(first.Failures, f => f.Item == Garden + ".html" && f.Reason.Contains("-03.mp3"));

        var id = await LessonIdAsync(a, "cloudberry-garden");
        var failed = await ExercisesAsync(a, id);
        Assert.Equal("Failed", failed.Status);
        var dictation = failed.Exercises.Single(e => e.Kind == "dictation");
        Assert.Equal(10, dictation.Questions.Count);
        Assert.Null(dictation.Questions[2].AudioUrl);
        Assert.NotNull(dictation.Questions[3].AudioUrl);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync(dictation.Questions[3].AudioUrl, Ct)).StatusCode);

        // 原站恢復後再同步：只補缺的那一個音檔，其他已下載的不重抓
        _factory.Origin.FailNext(Garden + "-03.mp3", 0);
        Assert.Equal("Succeeded", (await SyncAsync()).Status);
        var ready = await ExerciseAsync(a, id, "dictation");
        Assert.NotNull(ready.Questions[2].AudioUrl);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync(ready.Questions[2].AudioUrl, Ct)).StatusCode);
        Assert.Equal(1, _factory.Origin.CountRequests(Garden + "-04.mp3"));
        Assert.Equal(dictation.Id, ready.Id);
    }

    [Fact]
    public async Task 重新解析不連原站_題目與音檔沿用_成員的錯題保留()
    {
        using var a = await MemberAsync();
        await SyncAsync();
        var id = await LessonIdAsync(a, "cloudberry-garden");
        var dictation = await ExerciseAsync(a, id, "dictation");
        await SubmitOkAsync(a, dictation, new string?[10]);
        var before = await MistakesAsync(a);
        var requests = _factory.Origin.Requests.Count;

        using var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/lessons/{id}/reparse", null, Ct)).StatusCode);

        Assert.Equal(requests, _factory.Origin.Requests.Count);
        var after = await ExerciseAsync(a, id, "dictation");
        Assert.Equal(dictation.Id, after.Id);
        Assert.Equal(dictation.Questions.Select(q => (q.Position, q.Prompt, q.AudioUrl)), after.Questions.Select(q => (q.Position, q.Prompt, q.AudioUrl)));
        Assert.Equal(before.Select(m => m.QuestionId), (await MistakesAsync(a)).Select(m => m.QuestionId));
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync(after.Questions[0].AudioUrl, Ct)).StatusCode);
    }

    [Fact]
    public async Task 拼字與聽寫的作答需要成員身分()
    {
        await SyncAsync();
        using var anonymous = _factory.CreateClient();
        using var reader = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(reader, "clockwork-fox");
        var spelling = await ExerciseAsync(reader, id, "spelling");

        var response = await anonymous.PostAsJsonAsync($"/api/me/exercises/{spelling.Id}/attempts", new SubmitAttemptRequest([.. new string?[12]]), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        using var a = await MemberAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync($"/api/me/exercises/{spelling.Id}/attempts", new SubmitAttemptRequest(["only one"]), Ct)).StatusCode);
    }
}
