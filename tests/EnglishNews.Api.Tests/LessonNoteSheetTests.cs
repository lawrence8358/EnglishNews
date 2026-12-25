using System.Net;
using System.Net.Http.Json;
using System.Text;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Core.Data;
using EnglishNews.Web.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>課文筆記單：同步虛構課程 → 下載 PDF → 用 PdfPig 讀回，檢查孩子實際拿到的檔案。</summary>
public sealed class LessonNoteSheetTests : IDisposable
{
    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
            Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
        ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("cloudberry-garden", 0, "2026-12-10-cloudberry-garden-level-0.pdf")]
    [InlineData("cloudberry-garden", 3, "2026-12-10-cloudberry-garden-level-3.pdf")]
    [InlineData("clockwork-fox", 5, "2026-12-07-clockwork-fox-level-5.pdf")]
    public async Task 下載所選難度的_PDF_附件_檔名含日期_代稱與難度_且不可快取(string slug, int level, string fileName)
    {
        var client = await SyncedClientAsync();

        var response = await client.GetAsync(await UrlAsync(client, slug, level), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(fileName, response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var pdf = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.True(pdf.NumberOfPages >= 1);
    }

    [Fact]
    public async Task A4_直式一頁_依序是標題_所選難度的完整課文與手寫筆記橫線區()
    {
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 0);

        var page = Assert.Single(pdf.GetPages());
        Assert.Equal(595.3, page.Width, 0.5); // A4：210 × 297 mm
        Assert.Equal(841.9, page.Height, 0.5);
        var text = TextOf(pdf);
        Assert.StartsWith("Cloudberry opens a rooftop garden Cloudberry is a garden above the town. Mira grows beans in small blue boxes.", text);
        Assert.Contains("A friendly frog sings beside the pond.", text);
        Assert.EndsWith("Everyone hopes the warm seeds will wake up soon. 手寫筆記", text);
        // 其他難度的課文不會混進來
        Assert.DoesNotContain("A rooftop greenhouse has been called", text);
        Assert.DoesNotContain("Cloudberry floats above the town", text);

        var heading = page.GetWords().Single(w => Text(w) == "手寫筆記").BoundingBox;
        Assert.True(heading.Top < page.GetWords().Single(w => Text(w) == "soon.").BoundingBox.Bottom, "手寫筆記區應在課文下方");
        Assert.True(WritingLinesBelow(page, heading.Bottom) >= 10, "手寫筆記區應有可以書寫的橫線");
    }

    [Fact]
    public async Task 課文較長時換頁_不遺漏任何一句_手寫筆記區在課文之後()
    {
        var sentences = Enumerable.Range(1, 90).Select(n => $"Balloon number {n} drifts slowly across the quiet paper valley.").ToArray();
        var paragraphs = sentences.Chunk(15).Select(p => string.Join(' ', p));
        _factory.Origin.Override("2612/261210-cloudberry-garden-1.html",
            $"<html><body><div id=\"primary\"><article><p>{string.Join("<br><br>", paragraphs)}</p></article></div></body></html>");
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        Assert.True(pdf.NumberOfPages > 1);
        Assert.Equal($"Cloudberry opens a rooftop garden {string.Join(' ', sentences)} 手寫筆記", TextOf(pdf));
        var last = pdf.GetPage(pdf.NumberOfPages);
        Assert.True(WritingLinesBelow(last, last.GetWords().Single(w => Text(w) == "手寫筆記").BoundingBox.Bottom) >= 3);
    }

    [Fact]
    public async Task 標題與課文的罕見符號不會讓整份下載失敗()
    {
        _factory.Origin.Override("2612/261210-cloudberry-garden-1.html",
            "<html><body><div id=\"primary\"><article><p>Mira’s café sold “moon” tea — and 🫖 ᚠ signs. Everyone smiled.</p></article></div></body></html>");
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        var text = TextOf(pdf);
        Assert.Contains("Mira’s café sold “moon” tea — and", text);
        Assert.Contains("signs. Everyone smiled. 手寫筆記", text);
    }

    [Fact]
    public async Task 成員與管理員可下載_未登入回_401()
    {
        var admin = await SyncedClientAsync();
        var url = await UrlAsync(admin, "cloudberry-garden", 3);
        using var member = await _factory.CreateMemberClientAsync();
        using var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, Ct)).StatusCode);
    }

    [Fact]
    public async Task 課程不存在或難度不屬於該課回_404_錯誤代碼與課文端點一致()
    {
        var client = await SyncedClientAsync();

        await AssertErrorAsync(client, "/api/lessons/999/levels/3", HttpStatusCode.NotFound, "lesson_not_found");
        await AssertErrorAsync(client, $"/api/lessons/{await LessonIdAsync(client, "cloudberry-garden")}/levels/4", HttpStatusCode.NotFound, "level_not_found");
        await AssertErrorAsync(client, $"/api/lessons/{await LessonIdAsync(client, "clockwork-fox")}/levels/3", HttpStatusCode.NotFound, "level_not_found");
    }

    [Fact]
    public async Task 課文解析失敗或還沒下載回_409_錯誤代碼與課文端點一致()
    {
        _factory.Origin.Override("2612/261210-cloudberry-garden-1.html", "<html><body><p>We have moved!</p></body></html>");
        _factory.Origin.Override("2612/261210-cloudberry-garden-r.html", "<html><body><p>Coming soon</p></body></html>");
        var client = await SyncedClientAsync();
        var fox = await LessonIdAsync(client, "clockwork-fox");
        // 還沒下載課文：API 沒有辦法讓同步停在這個狀態，直接改資料
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>().Lessons.Where(l => l.Id == fox)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ContentStatus, LessonContentStatus.Pending), Ct);
        }

        await AssertErrorAsync(client, $"/api/lessons/{await LessonIdAsync(client, "cloudberry-garden")}/levels/0", HttpStatusCode.Conflict, "content_failed");
        await AssertErrorAsync(client, $"/api/lessons/{fox}/levels/5", HttpStatusCode.Conflict, "content_pending");
    }

    [Fact]
    public async Task 下載前後_成員的課程進度與學習統計不變_也不留下檔案()
    {
        var admin = await SyncedClientAsync();
        var url = await UrlAsync(admin, "cloudberry-garden", 3);
        using var member = await _factory.CreateMemberClientAsync();
        string[] records = ["/api/me/stats", "/api/me/lessons", "/api/me/lessons/dashboard"];
        var before = await Task.WhenAll(records.Select(r => member.GetStringAsync(r, Ct)));
        var files = MediaFiles();

        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync(url, Ct)).StatusCode);

        Assert.Equal(before, await Task.WhenAll(records.Select(r => member.GetStringAsync(r, Ct))));
        Assert.Equal(files, MediaFiles());

        string[] MediaFiles() => [.. Directory.EnumerateFiles(_factory.MediaPath, "*", SearchOption.AllDirectories).Order()];
    }

    /// <summary>課文端點與它的課文筆記單要回同樣的狀態與錯誤。</summary>
    private static async Task AssertErrorAsync(HttpClient client, string levelUrl, HttpStatusCode status, string code)
    {
        foreach (var url in new[] { levelUrl, $"{levelUrl}/note-sheet" })
        {
            var response = await client.GetAsync(url, Ct);
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
        }
    }

    private static async Task<PdfDocument> DownloadAsync(HttpClient client, string slug, int level) =>
        PdfDocument.Open(await client.GetByteArrayAsync(await UrlAsync(client, slug, level), Ct));

    /// <summary>整份 PDF 讀得到的文字，字與字之間以一個空白分隔（換行與換頁視為空白）。</summary>
    private static string TextOf(PdfDocument pdf) => string.Join(' ', pdf.GetPages().SelectMany(p => p.GetWords()).Select(Text));

    /// <summary>
    /// 字型裡「手」與部首「⼿」（U+2F3F）共用同一個字形，PDF 文字層記的是部首；NFKC 正規化後兩者相同，印出來也相同。
    /// </summary>
    private static string Text(Word word) => word.Text.Normalize(NormalizationForm.FormKC);

    /// <summary>某個高度以下，橫跨大部分頁寬的水平線數量。</summary>
    private static int WritingLinesBelow(Page page, double y) =>
        page.Paths.Select(p => p.GetBoundingRectangle()).Count(r => r is { } line && line.Top < y && line.Height < 2 && line.Width > page.Width / 2);

    private async Task<HttpClient> SyncedClientAsync()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);
        return client;
    }

    private static async Task<int> LessonIdAsync(HttpClient client, string slug) =>
        (await LessonsAsync(client)).Single(l => l.Slug == slug).Id;

    private static async Task<string> UrlAsync(HttpClient client, string slug, int level) =>
        $"/api/lessons/{await LessonIdAsync(client, slug)}/levels/{level}/note-sheet";
}
