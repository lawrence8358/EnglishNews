using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 聽力逐句重播（#17）的整合測試：管理員觸發同步（假原站讀 repo 的虛構樣本）→ 呼叫逐句 API → 檢查句子與單句音檔。
/// 原站沒有逐句時間軸，逐句重播用聽寫的 10 段單句音檔；A-B 循環與字幕開關是前端的播放器狀態，由 Playwright E2E 驗證。
/// </summary>
public sealed class ListeningSentencesTests : IDisposable
{
    private const string Garden = "2612/261210-cloudberry-garden";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
            Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
        ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    private async Task SyncAsync()
    {
        using var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
    }

    private static async Task<int> LessonIdAsync(HttpClient client, string slug) =>
        (await LessonsAsync(client)).Single(l => l.Slug == slug).Id;

    private static async Task<LessonSentencesResponse> SentencesAsync(HttpClient client, int lessonId) =>
        (await client.GetFromJsonAsync<LessonSentencesResponse>($"/api/lessons/{lessonId}/sentences", Ct))!;

    [Fact]
    public async Task 同步後列出聽寫的_10_句_依句序排列_每句有文字與本站的單句音檔()
    {
        await SyncAsync();
        using var client = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(client, "cloudberry-garden");

        var result = await SentencesAsync(client, id);

        Assert.Equal(10, result.Sentences.Count);
        Assert.Equal(Enumerable.Range(0, 10), result.Sentences.Select(s => s.Position));
        Assert.Equal("A rooftop greenhouse was described in the town journal.", result.Sentences[0].Text);
        Assert.Equal("A warm blanket covered every seed box.", result.Sentences[9].Text);

        // 音檔位址是本站的（不是原站），而且真的取得到 MP3
        var dictationId = (await client.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{id}/exercises", Ct))!
            .Exercises.Single(e => e.Kind == "dictation").Id;
        Assert.All(result.Sentences, s =>
        {
            Assert.Equal($"/api/exercises/{dictationId}/questions/{s.Position}/audio", s.AudioUrl);
            Assert.DoesNotContain("breakingnewsenglish", s.AudioUrl);
        });
        var audio = await client.GetAsync(result.Sentences[4].AudioUrl, Ct);
        Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
        Assert.Equal("audio/mpeg", audio.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task 回傳內容不含原站網址()
    {
        await SyncAsync();
        using var anonymous = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(anonymous, "cloudberry-garden");

        var raw = await anonymous.GetStringAsync($"/api/lessons/{id}/sentences", Ct);

        Assert.DoesNotContain("breakingnewsenglish", raw);
        Assert.DoesNotContain("http", raw);
    }

    [Fact]
    public async Task 單句音檔下載失敗的句子不列出_補抓後才出現()
    {
        _factory.Origin.FailNext(Garden + "-03.mp3", 100);
        using var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal("CompletedWithErrors", (await RunAsync(admin)).Status);
        using var client = await _factory.CreateMemberClientAsync();
        var id = await LessonIdAsync(client, "cloudberry-garden");

        var partial = await SentencesAsync(client, id);

        // 沒有音檔就不能逐句播放：第 3 句（位置 2）不列出，其他句照常，位置維持原本的句序
        Assert.Equal(9, partial.Sentences.Count);
        Assert.Equal([0, 1, 3, 4, 5, 6, 7, 8, 9], partial.Sentences.Select(s => s.Position));

        // 原站恢復後再同步：補抓缺的音檔，這句就出現了
        _factory.Origin.FailNext(Garden + "-03.mp3", 0);
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
        var complete = await SentencesAsync(client, id);
        Assert.Equal(10, complete.Sentences.Count);
        Assert.Equal("Mira counted seven sleepy seeds.", complete.Sentences[2].Text);
    }

    [Fact]
    public async Task 找不到的課程回_404()
    {
        await SyncAsync();
        using var client = await _factory.CreateMemberClientAsync();

        var response = await client.GetAsync("/api/lessons/999999/sentences", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("lesson_not_found", (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
    }
}
