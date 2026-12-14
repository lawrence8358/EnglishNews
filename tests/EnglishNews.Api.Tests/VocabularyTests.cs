using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>從管理員同步到公開單字 API 的整合測試，原站僅讀 repo 樣本。</summary>
public sealed class VocabularyTests : IDisposable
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

    private static async Task<int> GardenId(HttpClient client) => (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden").Id;
    private static async Task<LessonVocabularyResponse> Get(HttpClient client, int id) => (await client.GetFromJsonAsync<LessonVocabularyResponse>($"/api/lessons/{id}/vocabulary", Ct))!;

    [Fact]
    public async Task 管理員同步後公開內容_API_回傳已核對的本課單字表()
    {
        var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
        var id = await GardenId(admin);
        using var anonymous = await _factory.CreateMemberClientAsync();
        var result = await Get(anonymous, id);
        Assert.Equal("Ready", result.Status);
        Assert.Null(result.Error);
        Assert.Equal(14, result.Entries.Count);
        Assert.Equal("journal", result.Entries[0].Word);
        Assert.StartsWith("A small publication", result.Entries[0].Definition);
        Assert.Contains("town journal.", result.Entries[0].Example);
        Assert.True(File.Exists(Path.Combine(_factory.MediaPath, "source", Garden + ".pdf")));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/lessons/99999/vocabulary", Ct)).StatusCode);
    }

    [Fact]
    public async Task 沒有單字區段時回明確_Missing_狀態與空清單()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", Garden + ".html");
        _factory.Origin.Override(Garden + ".html", File.ReadAllText(file).Replace("<h3>Vocabulary</h3>", "<h3>其他區段</h3>"));
        var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
        var result = await Get(admin, await GardenId(admin));
        Assert.Equal("Missing", result.Status);
        Assert.Empty(result.Entries);
        // 主課程頁的其他練習（是非題、同義字配對…）答案在 PDF，所以 PDF 仍下載一次
        Assert.Equal(1, _factory.Origin.CountRequests(Garden + ".pdf"));
    }

    [Fact]
    public async Task 缺_PDF_不影響閱讀與例句_下次同步補齊解釋且不重抓主頁()
    {
        _factory.Origin.FailNext(Garden + ".pdf", 100, HttpStatusCode.NotFound);
        var admin = await _factory.CreateAdminClientAsync();
        var first = await RunAsync(admin);
        Assert.Equal("CompletedWithErrors", first.Status);
        // 單字解釋與主課程頁練習的答案都要用 PDF：兩者都記入同步紀錄，下次同步重試
        Assert.Equal(2, first.Failures.Count);
        Assert.Contains(first.Failures, f => f.Reason.Contains("單字解釋"));
        Assert.Contains(first.Failures, f => f.Reason.Contains("主課程頁練習的PDF"));
        var id = await GardenId(admin);
        var failed = await Get(admin, id);
        Assert.Equal("Failed", failed.Status);
        Assert.Equal(14, failed.Entries.Count);
        Assert.All(failed.Entries, w => Assert.Null(w.Definition));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/lessons/{id}/levels/3", Ct)).StatusCode);

        _factory.Origin.FailNext(Garden + ".pdf", 0);
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
        Assert.Equal("Ready", (await Get(admin, id)).Status);
        Assert.Equal(1, _factory.Origin.CountRequests(Garden + ".html"));
    }

    [Fact]
    public async Task 重新解析重建單字且重複執行不重複_不連原站()
    {
        var admin = await _factory.CreateAdminClientAsync();
        await RunAsync(admin);
        var id = await GardenId(admin);
        var expected = await Get(admin, id);
        var requests = _factory.Origin.Requests.Count;
        for (var count = 0; count < 2; count++)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/lessons/{id}/reparse", null, Ct)).StatusCode);
            var result = await Get(admin, id);
            Assert.Equal("Ready", result.Status);
            Assert.Equal(expected.Entries, result.Entries);
        }
        Assert.Equal(requests, _factory.Origin.Requests.Count);
    }

    [Fact]
    public async Task 重新解析缺保存_PDF_時解釋留空_不偷偷下載()
    {
        var admin = await _factory.CreateAdminClientAsync();
        await RunAsync(admin);
        var id = await GardenId(admin);
        File.Delete(Path.Combine(_factory.MediaPath, "source", Garden + ".pdf"));
        var requests = _factory.Origin.Requests.Count;
        await admin.PostAsync($"/api/lessons/{id}/reparse", null, Ct);
        var result = await Get(admin, id);
        Assert.Equal("Failed", result.Status);
        Assert.Contains("沒有保存的來源 PDF", result.Error);
        Assert.All(result.Entries, w => Assert.Null(w.Definition));
        Assert.Equal(requests, _factory.Origin.Requests.Count);
    }
}
