using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Core.Data;
using EnglishNews.Web.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 課程頁與 4 難度課文（#6）：觸發同步 → 呼叫課程內容 API → 檢查回傳。
/// 假原站讀虛構樣本 <c>tests/fixtures/source-site</c>（兩課的主課程頁、各 Level 頁與 -r.html），其餘課讀手寫補充樣本。
/// </summary>
public sealed class LessonContentTests : IDisposable
{
    private const string Garden = "2612/261210-cloudberry-garden";
    private const string Fox = "2612/261207-clockwork-fox";

    private static readonly string FixturesRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site");
    private static readonly string SupplementRoot = Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin");

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([FixturesRoot, SupplementRoot]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Easier_課同步後可依_Level_0_到_3_取得課文_沒有_4_到_6()
    {
        var client = await _factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(client)).Status);

        var lesson = await DetailAsync(client, "cloudberry-garden");
        Assert.Equal("Easier", lesson.Difficulty);
        Assert.Equal([0, 1, 2, 3], lesson.Levels);
        Assert.Equal(3, lesson.DefaultLevel);
        Assert.Equal("Ready", lesson.ContentStatus);
        Assert.Null(lesson.ContentError);
        Assert.Equal("Cloudberry opens a rooftop garden", lesson.Title);

        var level0 = await LevelAsync(client, lesson.Id, 0);
        Assert.Equal(0, level0.Level);
        Assert.Equal(2, level0.Paragraphs.Count);
        Assert.Equal("Cloudberry is a garden above the town.", level0.Paragraphs[0].Sentences[0]);
        Assert.Equal("Everyone hopes the warm seeds will wake up soon.", level0.Paragraphs[1].Sentences[^1]);
        Assert.InRange(level0.WordCount, 80, 120);

        var level3 = await LevelAsync(client, lesson.Id, 3);
        Assert.StartsWith("A rooftop greenhouse has been called", level3.Paragraphs[0].Sentences[0]);
        Assert.True(level3.WordCount > level0.WordCount, "Level 3 的課文應比 Level 0 長");

        // 每個難度的課文都不同，且不含廣告與宣傳
        var texts = new List<string>();
        foreach (var level in lesson.Levels)
        {
            var text = string.Join(' ', (await LevelAsync(client, lesson.Id, level)).Paragraphs.SelectMany(p => p.Sentences));
            Assert.DoesNotContain("Try the same news story", text);
            Assert.DoesNotContain("Advertisement", text);
            Assert.DoesNotContain("example.com", text);
            texts.Add(text);
        }
        Assert.Equal(4, texts.Distinct().Count());

        foreach (var level in new[] { 4, 5, 6 })
        {
            var response = await client.GetAsync($"/api/lessons/{lesson.Id}/levels/{level}", Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("level_not_found", (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
        }
    }

    [Fact]
    public async Task Harder_課只有_Level_4_到_6()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);

        var lesson = await DetailAsync(client, "clockwork-fox");
        Assert.Equal("Harder", lesson.Difficulty);
        Assert.Equal([4, 5, 6], lesson.Levels);
        Assert.Equal(6, lesson.DefaultLevel);

        Assert.Equal("A clockwork fox is exploring a tunnel below the bakery.", (await LevelAsync(client, lesson.Id, 4)).Paragraphs[0].Sentences[0]);
        Assert.Equal(2, (await LevelAsync(client, lesson.Id, 5)).Paragraphs.Count);
        Assert.StartsWith("A clockwork fox has uncovered", (await LevelAsync(client, lesson.Id, 6)).Paragraphs[0].Sentences[0]);

        foreach (var level in new[] { 0, 1, 2, 3 })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/lessons/{lesson.Id}/levels/{level}", Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task 同步保存各難度課文頁的原始_HTML()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);

        foreach (var page in new[] { $"{Garden}-0.html", $"{Garden}-1.html", $"{Garden}-2.html", $"{Garden}-r.html", $"{Fox}-4.html", $"{Fox}-5.html", $"{Fox}-r.html" })
        {
            var saved = Path.Combine(_factory.MediaPath, "raw", page.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(saved), $"{page} 應保存在 {saved}");
            Assert.Equal(1, _factory.Origin.CountRequests(page));
        }
    }

    [Fact]
    public async Task 課文解析失敗時同步紀錄有明確原因_課程頁標示內容解析失敗()
    {
        // 原站改版：Level 1 頁沒有課文區塊，-r.html 也找不到任何難度
        _factory.Origin.Override($"{Garden}-1.html", "<html><body><div id=\"primary\"><p>We have moved!</p></div></body></html>");
        _factory.Origin.Override($"{Garden}-r.html", "<html><body><p>Coming soon</p></body></html>");
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        Assert.Equal("CompletedWithErrors", run.Status);
        var failure = Assert.Single(run.Failures);
        Assert.Equal($"{Garden}.html", failure.Item);
        Assert.Contains("課文解析失敗", failure.Reason);
        Assert.Contains($"Level 1（{Garden}-1.html）找不到課文區塊", failure.Reason);

        // 課程照樣出現在清單，課程頁拿得到失敗原因
        var lesson = await DetailAsync(client, "cloudberry-garden");
        Assert.Equal("Failed", lesson.ContentStatus);
        Assert.Equal(failure.Reason, lesson.ContentError);

        var response = await client.GetAsync($"/api/lessons/{lesson.Id}/levels/0", Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!;
        Assert.Equal("content_failed", error.Code);
        Assert.Equal(failure.Reason, error.Message);

        // 其他課不受影響
        Assert.Equal("Ready", (await DetailAsync(client, "clockwork-fox")).ContentStatus);
    }

    [Fact]
    public async Task Level_頁缺課文時改用_r_頁的同一難度()
    {
        _factory.Origin.Override($"{Garden}-1.html", "<html><body><p>We have moved!</p></body></html>");
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        Assert.Equal("Succeeded", run.Status);
        var lesson = await DetailAsync(client, "cloudberry-garden");
        Assert.Equal("Ready", lesson.ContentStatus);
        Assert.Equal(
            "Cloudberry floats above the town on a quiet morning.",
            (await LevelAsync(client, lesson.Id, 1)).Paragraphs[0].Sentences[0]);
    }

    [Fact]
    public async Task 課文頁抓取失敗時下次同步補上_已保存的頁面不重抓()
    {
        _factory.Origin.FailNext($"{Garden}-2.html", times: 100);
        _factory.Origin.FailNext($"{Garden}-r.html", times: 100);
        var client = await _factory.CreateAdminClientAsync();

        var first = await RunAsync(client);
        var failure = Assert.Single(first.Failures);
        Assert.Contains("503", failure.Reason);
        Assert.Equal("Failed", (await DetailAsync(client, "cloudberry-garden")).ContentStatus);

        _factory.Origin.FailNext($"{Garden}-2.html", times: 0);
        _factory.Origin.FailNext($"{Garden}-r.html", times: 0);
        var second = await RunAsync(client);

        Assert.Equal("Succeeded", second.Status);
        Assert.Equal(0, second.NewLessonCount);
        Assert.Equal("Ready", (await DetailAsync(client, "cloudberry-garden")).ContentStatus);
        Assert.Equal(1, _factory.Origin.CountRequests($"{Garden}.html"));
        Assert.Equal(1, _factory.Origin.CountRequests($"{Garden}-0.html"));
    }

    [Fact]
    public async Task 以保存的原始_HTML_重新解析_不重新抓取()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);
        var lesson = await DetailAsync(client, "cloudberry-garden");
        var expected = await LevelAsync(client, lesson.Id, 2);

        // 模擬解析器修正後要重建課文：清掉已解析的課文
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
            await db.LessonLevels.Where(l => l.LessonId == lesson.Id).ExecuteDeleteAsync(Ct);
            await db.Lessons.Where(l => l.Id == lesson.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ContentStatus, LessonContentStatus.Pending), Ct);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync($"/api/lessons/{lesson.Id}/levels/2", Ct)).StatusCode);
        var requests = _factory.Origin.Requests.Count;

        var response = await client.PostAsync($"/api/lessons/{lesson.Id}/reparse", null, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Ready", (await response.Content.ReadFromJsonAsync<LessonDetailResponse>(Ct))!.ContentStatus);
        var reparsed = await LevelAsync(client, lesson.Id, 2);
        Assert.Equal(expected.WordCount, reparsed.WordCount);
        Assert.Equal(expected.Paragraphs.SelectMany(p => p.Sentences), reparsed.Paragraphs.SelectMany(p => p.Sentences));
        Assert.Equal(requests, _factory.Origin.Requests.Count); // 沒有連原站
    }

    [Fact]
    public async Task 重新解析時沒有保存的原始_HTML_就標示失敗_不會去抓()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);
        var lesson = await DetailAsync(client, "cloudberry-garden");
        File.Delete(Path.Combine(_factory.MediaPath, "raw", "2612", "261210-cloudberry-garden-0.html"));
        File.Delete(Path.Combine(_factory.MediaPath, "raw", "2612", "261210-cloudberry-garden-r.html"));
        var requests = _factory.Origin.Requests.Count;

        var response = await client.PostAsync($"/api/lessons/{lesson.Id}/reparse", null, Ct);

        var detail = (await response.Content.ReadFromJsonAsync<LessonDetailResponse>(Ct))!;
        Assert.Equal("Failed", detail.ContentStatus);
        Assert.Contains("Level 0", detail.ContentError);
        Assert.Contains("沒有保存的原始 HTML", detail.ContentError);
        Assert.Equal(requests, _factory.Origin.Requests.Count);
    }

    [Fact]
    public async Task 重新解析只有管理員能用()
    {
        var admin = await _factory.CreateAdminClientAsync();
        await RunAsync(admin);
        var lesson = await DetailAsync(admin, "cloudberry-garden");

        // 課文沒登入讀不到（401）；成員可以讀，但重新解析是維護操作：成員 403、沒登入 401
        using var anonymous = _factory.CreateClient();
        using var member = await _factory.CreateMemberClientAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/lessons/{lesson.Id}/levels/3", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"/api/lessons/{lesson.Id}/levels/3", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"/api/lessons/{lesson.Id}/reparse", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"/api/lessons/{lesson.Id}/reparse", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task 不存在的課程回_404()
    {
        var client = await _factory.CreateAdminClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/lessons/999", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/lessons/999/levels/3", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/lessons/999/reparse", null, Ct)).StatusCode);
    }

    private static async Task<LessonDetailResponse> DetailAsync(HttpClient client, string slug)
    {
        var summary = (await LessonsAsync(client)).Single(l => l.Slug == slug);
        return (await client.GetFromJsonAsync<LessonDetailResponse>($"/api/lessons/{summary.Id}", Ct))!;
    }

    private static async Task<LessonLevelResponse> LevelAsync(HttpClient client, int id, int level) =>
        (await client.GetFromJsonAsync<LessonLevelResponse>($"/api/lessons/{id}/levels/{level}", Ct))!;
}
