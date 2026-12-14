using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

public sealed class LessonListTests : IDisposable
{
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
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/session", new { memberId = member!.Id, pin = "1234" }, Ct)).StatusCode);
        return client;
    }

    /// <summary>同步只有管理員能觸發。</summary>
    private async Task SyncAsAdminAsync()
    {
        using var admin = await _factory.CreateAdminClientAsync();
        await RunAsync(admin);
    }

    private static async Task<List<PersonalLessonResponse>> ListAsync(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<List<PersonalLessonResponse>>("/api/me/lessons" + query, Ct))!;

    [Fact]
    public async Task 同步後可搜尋標題與摘要單字_難度與日期排序正確()
    {
        using var client = await MemberAsync();
        await SyncAsAdminAsync();
        var all = await ListAsync(client);
        Assert.Equal(10, all.Count);
        Assert.Equal(all.OrderByDescending(l => l.Date).ThenBy(l => l.Slug), all);
        var title = Assert.Single(await ListAsync(client, "?q=CLOUDBERRY"));
        Assert.Equal("cloudberry-garden", title.Slug);
        // 摘要取自原站的 description，確認不只比對標題。
        var word = title.Summary.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .First(w => w.Length > 4 && !title.Title.Contains(w, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(await ListAsync(client, "?q=" + Uri.EscapeDataString(word)), l => l.Id == title.Id);
        foreach (var difficulty in new[] { "Easier", "Harder" })
        {
            var filtered = await ListAsync(client, "?difficulty=" + difficulty);
            Assert.NotEmpty(filtered);
            Assert.All(filtered, l => Assert.Equal(difficulty, l.Difficulty));
        }
        Assert.Empty(await ListAsync(client, "?q=不存在的關鍵字"));
        Assert.Empty(await ListAsync(client, "?q=%25_%25"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/me/lessons?difficulty=unknown", Ct)).StatusCode);
        var publicSearch = await client.GetFromJsonAsync<List<LessonSummaryResponse>>("/api/lessons?q=CLOUDBERRY&difficulty=" + title.Difficulty, Ct);
        Assert.Equal(title.Id, Assert.Single(publicSearch!).Id);
    }

    [Fact]
    public async Task 收藏依成員隔離_重複收藏冪等_進度依練習完成度且完成後不在未完成清單()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsAdminAsync();
        var lesson = (await ListAsync(a))[0];
        var favorite = $"/api/me/lessons/{lesson.Id}/favorite";
        Assert.Equal(0, lesson.Progress);
        Assert.False(lesson.IsFavorite);
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.NoContent, (await a.PutAsync(favorite, null, Ct)).StatusCode);
        Assert.Equal(lesson.Id, Assert.Single(await ListAsync(a, "?favorites=true&difficulty=" + lesson.Difficulty + "&q=cloudberry")).Id);
        Assert.Empty(await ListAsync(b, "?favorites=true"));

        // 所有可批改練習都交過作答才是 100%，只影響作答的成員
        var exercises = await a.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lesson.Id}/exercises", Ct);
        foreach (var exercise in exercises!.Exercises.Where(e => e.HasAnswers))
        {
            var submitted = await a.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts",
                new SubmitAttemptRequest([.. exercise.Questions.Select(_ => (string?)"x")]), Ct);
            Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        }
        Assert.Equal(100, (await ListAsync(a))[0].Progress);
        Assert.Equal(0, (await ListAsync(b))[0].Progress);
        var summary = (await a.GetFromJsonAsync<LessonDashboardResponse>("/api/me/lessons/dashboard", Ct))!;
        Assert.Equal(exercises.Exercises.Where(e => e.HasAnswers).Sum(e => e.Questions.Count), summary.WeeklyQuestions);
        Assert.Equal(1, summary.WeeklyStudyDays);
        var mistakes = await a.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/me/mistakes", Ct);
        Assert.Equal(mistakes.GetArrayLength(), summary.Mistakes);
        Assert.Equal(0, (await b.GetFromJsonAsync<LessonDashboardResponse>("/api/me/lessons/dashboard", Ct))!.WeeklyQuestions);
        Assert.DoesNotContain(await ListAsync(a, "?unfinished=true"), l => l.Id == lesson.Id);
        Assert.Equal(10, (await ListAsync(b, "?unfinished=true")).Count);
        await a.DeleteAsync(favorite, Ct);
        Assert.Empty(await ListAsync(a, "?favorites=true"));
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync(favorite, Ct)).StatusCode);
    }

    [Fact]
    public async Task 閱讀位置驗證難度與段落_跨成員隔離_可回到最新閱讀課程()
    {
        using var a = await MemberAsync();
        using var b = await MemberAsync();
        await SyncAsAdminAsync();
        var lesson = (await ListAsync(a))[0];
        var detail = await a.GetFromJsonAsync<LessonDetailResponse>($"/api/lessons/{lesson.Id}", Ct);
        var level = detail!.DefaultLevel;
        var text = await a.GetFromJsonAsync<LessonLevelResponse>($"/api/lessons/{lesson.Id}/levels/{level}", Ct);
        var url = $"/api/me/lessons/{lesson.Id}/reading-position";
        Assert.Null((await a.GetFromJsonAsync<LessonDashboardResponse>("/api/me/lessons/dashboard", Ct))!.ContinueLesson);
        foreach (var invalid in new[] { new ReadingPositionRequest(99, 1), new(level, 0), new(level, text!.Paragraphs.Count + 1) })
            Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync(url, invalid, Ct)).StatusCode);
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.NoContent, (await a.PutAsJsonAsync(url, new ReadingPositionRequest(level, text!.Paragraphs.Count), Ct)).StatusCode);
        var dashboardResponse = await a.GetAsync("/api/me/lessons/dashboard", Ct);
        Assert.Equal("no-store", dashboardResponse.Headers.CacheControl!.ToString());
        var dashboard = (await dashboardResponse.Content.ReadFromJsonAsync<LessonDashboardResponse>(Ct))!;
        Assert.Equal(lesson.Id, dashboard.ContinueLesson!.Id);
        Assert.Equal(level, dashboard.ContinueLesson.Level);
        Assert.Equal(text!.Paragraphs.Count, dashboard.ContinueLesson.Paragraph);
        Assert.Equal(0, dashboard.ContinueLesson.Progress);
        Assert.Equal(1, dashboard.WeeklyReadLessons);
        Assert.Equal(0, dashboard.DueFlashcards);
        var words = await a.GetFromJsonAsync<LessonVocabularyResponse>($"/api/lessons/{lesson.Id}/vocabulary", Ct);
        Assert.Equal(HttpStatusCode.Created, (await a.PostAsJsonAsync($"/api/me/lessons/{lesson.Id}/flashcards", new { word = words!.Entries[0].Word }, Ct)).StatusCode);
        Assert.Equal(1, (await a.GetFromJsonAsync<LessonDashboardResponse>("/api/me/lessons/dashboard", Ct))!.DueFlashcards);
        Assert.Equal(0, (await b.GetFromJsonAsync<LessonDashboardResponse>("/api/me/lessons/dashboard", Ct))!.DueFlashcards);
        Assert.Null((await b.GetFromJsonAsync<LessonDashboardResponse>("/api/me/lessons/dashboard", Ct))!.ContinueLesson);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PutAsJsonAsync(url, new ReadingPositionRequest(level, 1), Ct)).StatusCode);
        Assert.Equal(1, (await a.GetFromJsonAsync<LessonDashboardResponse>("/api/me/lessons/dashboard", Ct))!.ContinueLesson!.Paragraph);
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(url, new ReadingPositionRequest(level, 1), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/lessons/dashboard", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.PutAsJsonAsync("/api/me/lessons/999/reading-position", new ReadingPositionRequest(level, 1), Ct)).StatusCode);
    }

    [Fact]
    public async Task 個人端點需要身分_不存在課程有明確狀態碼()
    {
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/lessons", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsync("/api/me/lessons/1/favorite", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync("/api/me/lessons/1/favorite", Ct)).StatusCode);
        using var member = await MemberAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await member.PutAsync("/api/me/lessons/999/favorite", null, Ct)).StatusCode);
    }
}
