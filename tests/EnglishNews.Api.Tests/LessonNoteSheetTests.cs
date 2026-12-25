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
using UglyToad.PdfPig.Core;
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
        var text = BodyOf(pdf);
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
    public async Task 頁首有難度_課程日期與字數_右側有姓名與日期手寫欄_都在標題上方()
    {
        OverrideText("Mira found a tiny green door. It was locked.");
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        var page = Assert.Single(pdf.GetPages());
        var header = page.GetWords().Where(w => w.BoundingBox.Bottom > WordAt(page, "Cloudberry").Top).ToArray();
        Assert.Equal("難度1・2026年12月10日・約9字姓名日期", string.Concat(header.Select(Text)));
        foreach (var label in new[] { "姓名", "日期" })
        {
            var box = header.Single(w => Text(w) == label).BoundingBox;
            Assert.True(box.Left > page.Width / 2, $"「{label}」應在右側");
            // 標籤右邊要有一條可以寫字的線（至少 20 mm）
            Assert.Contains(HorizontalLines(page), l => l.Left >= box.Right && l.Left < box.Right + 12 && l.Width > 56 && Math.Abs(l.Bottom - box.Bottom) < 8);
        }
    }

    [Fact]
    public async Task 每頁頁尾都有課名_難度與頁碼()
    {
        OverrideText([.. Enumerable.Repeat(string.Join(' ', Enumerable.Repeat("The paper boat sailed past the sleepy lantern.", 20)), 5)]);
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        var pages = pdf.NumberOfPages;
        Assert.True(pages > 1);
        Assert.All(pdf.GetPages(), p => Assert.Equal($"Cloudberryopensarooftopgarden・難度1{p.Number}/{pages}", FooterOf(p)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task 本課單字以點線底線標示_位置與網頁相同(int level)
    {
        var client = await SyncedClientAsync();
        var id = await LessonIdAsync(client, "cloudberry-garden");
        var onWeb = (await client.GetFromJsonAsync<LessonLevelResponse>($"/api/lessons/{id}/levels/{level}", Ct))!;

        using var pdf = await DownloadAsync(client, "cloudberry-garden", level);

        var expected = string.Concat(onWeb.Paragraphs.SelectMany(p => p.Sentences.Zip(p.Marks, (sentence, marks) =>
            Bracketed(sentence.Select((c, i) => (c.ToString(), marks.Any(m => m.Start <= i && i < m.End)))))));
        Assert.Contains('[', expected);
        Assert.Equal(expected, UnderlinedTextOf(pdf));
    }

    [Fact]
    public async Task 單字在行首行尾_緊鄰標點或片語跨行時_底線只涵蓋單字本身()
    {
        // 片語 keepers of seeds 重複夠多次，一定有幾次跨行，也有單字落在行首與行尾
        OverrideText(
            "“Journal,” said Mira (painted). The senior's plan: covered-up seeds!",
            string.Join(' ', Enumerable.Repeat("Two keepers of seeds waved.", 40)),
            "Rewards");
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        Assert.Equal(
            "“[Journal],”saidMira([painted]).The[senior]'s[plan]:[covered]-upseeds!"
            + string.Concat(Enumerable.Repeat("Two[keepersofseeds]waved.", 40)) + "[Rewards]",
            UnderlinedTextOf(pdf));
        var words = pdf.GetPage(1).GetWords().ToArray();
        Assert.Contains(words.Zip(words.Skip(1)), pair => Text(pair.First) == "of" && Text(pair.Second) == "seeds"
            && pair.Second.BoundingBox.Top < pair.First.BoundingBox.Bottom);
    }

    [Fact]
    public async Task 沒有單字資料時仍能產生_課文完整但沒有標示()
    {
        var origin = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612", "261210-cloudberry-garden.html");
        _factory.Origin.Override("2612/261210-cloudberry-garden.html", File.ReadAllText(origin).Replace("<h3>Vocabulary</h3>", "<h3>其他區段</h3>"));
        OverrideText("The keepers of seeds painted a journal.");
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        Assert.Equal("Thekeepersofseedspaintedajournal.", UnderlinedTextOf(pdf));
        Assert.EndsWith("The keepers of seeds painted a journal. 手寫筆記", BodyOf(pdf));
    }

    [Fact]
    public async Task 課名很長時在標題與頁尾折行_不截斷也不蓋到其他內容()
    {
        const string title = "Cloudberry opens a rooftop garden where patient keepers, sleepy frogs and one very cheerful brass beetle grow moonflowers for the whole town";
        var rss = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "rss", "breakingnewsenglish.xml");
        _factory.Origin.Override("breakingnewsenglish", File.ReadAllText(rss).Replace("Cloudberry opens a rooftop garden", title));
        OverrideText("Mira found a tiny green door.");
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        var page = Assert.Single(pdf.GetPages());
        Assert.Equal($"{title} Mira found a tiny green door. 手寫筆記", BodyOf(pdf));
        Assert.Equal($"{title}・難度 1".Replace(" ", ""), FooterOf(page).Replace("1/1", ""));
        Assert.True(HorizontalLines(page).Where(l => l.Width > page.Width / 2).Min(l => l.Bottom) > page.GetWords().Where(InFooter).Max(w => w.BoundingBox.Top), "橫線不應蓋到頁尾");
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
        Assert.Equal($"Cloudberry opens a rooftop garden {string.Join(' ', sentences)} 手寫筆記", BodyOf(pdf));
        var last = pdf.GetPage(pdf.NumberOfPages);
        Assert.True(WritingLinesBelow(last, last.GetWords().Single(w => Text(w) == "手寫筆記").BoundingBox.Bottom) >= 3);
    }

    /// <summary>句數涵蓋：遠低於界線、界線前後逐句增加、課文剛好排到頁尾、剛超過一頁，以及第二頁的界線前後。</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(25)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(34)]
    [InlineData(55)]
    [InlineData(56)]
    [InlineData(57)]
    [InlineData(58)]
    [InlineData(68)]
    [InlineData(69)]
    [InlineData(70)]
    public async Task 剩餘空間至少三分之一頁時手寫筆記區填滿該頁_否則移到新的一頁占滿整頁(int sentences)
    {
        var text = string.Join(' ', Enumerable.Repeat("The paper boat sailed past a sleepy lantern and nobody in the village noticed.", sentences));
        OverrideText(text);
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        Assert.Equal($"Cloudberry opens a rooftop garden {text} 手寫筆記", BodyOf(pdf)); // 沒有遺漏，也只有一個手寫筆記區
        var pages = pdf.GetPages().ToArray();
        var third = pages[0].Height / 3;
        var (textPage, textBottom) = pages.SelectMany(p => p.GetWords().Where(w => Text(w) == "noticed.").Select(w => (p, w.BoundingBox.Bottom))).Last();
        var notes = pages[^1]; // 手寫筆記區一定在最後一頁，後面沒有空白頁
        var heading = WordAt(notes, "手寫筆記");
        var separator = HorizontalLines(notes).Where(l => l.Bottom > heading.Top && l.Width > notes.Width / 2).Min(l => l.Bottom);
        if (notes.Number == textPage.Number)
        {
            Assert.True(separator < textBottom, "手寫筆記區應在課文下方");
            Assert.True(separator - ContentBottom(notes) >= third - Millimetres(5), "同一頁的手寫筆記區應至少有三分之一頁（扣掉與課文的間隔）");
        }
        else
        {
            Assert.Equal(textPage.Number + 1, notes.Number);
            // 課文最後一行的行高比字形低一些，留 4 mm 容許誤差
            Assert.True(textBottom - ContentBottom(textPage) < third + Millimetres(4), "剩餘空間夠時不應換頁");
            Assert.True(separator > notes.Height - Millimetres(18), "移到新的一頁時應從頁面最上方開始");
        }

        var lines = HorizontalLines(notes).Where(l => l.Top < heading.Bottom && l.Width > notes.Width / 2).Select(l => l.Bottom).OrderDescending().ToArray();
        Assert.All(lines.Zip(lines.Skip(1)), pair => Assert.Equal(Millimetres(9), pair.First - pair.Second, 0.5));
        // 橫線一直畫到頁尾上方：最後一條與頁尾文字之間（間隔 3 mm 與行高約 2.5 mm）放不下另一條
        Assert.InRange(lines[^1] - ContentBottom(notes), -0.5, Millimetres(9 + 2.6));
    }

    [Fact]
    public async Task 標題與課文的罕見符號不會讓整份下載失敗()
    {
        _factory.Origin.Override("2612/261210-cloudberry-garden-1.html",
            "<html><body><div id=\"primary\"><article><p>Mira’s café sold “moon” tea — and 🫖 ᚠ signs. Everyone smiled.</p></article></div></body></html>");
        var client = await SyncedClientAsync();

        using var pdf = await DownloadAsync(client, "cloudberry-garden", 1);

        var text = BodyOf(pdf);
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

    /// <summary>標題、課文與手寫筆記區的文字，不含頁首與頁尾；字與字之間以一個空白分隔（換行與換頁視為空白）。</summary>
    private static string BodyOf(PdfDocument pdf) => string.Join(' ', pdf.GetPages()
        .SelectMany(p => p.GetWords().Where(w => !InFooter(w) && !(p.Number == 1 && w.BoundingBox.Bottom > p.Height - Millimetres(22)))).Select(Text));

    private static string FooterOf(Page page) => string.Concat(page.GetWords().Where(InFooter).Select(Text));

    /// <summary>頁尾印在紙張最下方 18 mm 內。</summary>
    private static bool InFooter(Word word) => word.BoundingBox.Top < Millimetres(18);

    private static double Millimetres(double value) => value * 72 / 25.4;

    /// <summary>
    /// 字型讓「手」與部首「⼿」（U+2F3F）、「・」與「·」（U+00B7）共用字形，PDF 文字層記的是後者；印出來相同，讀回時換成原本的字。
    /// </summary>
    private static string Text(Word word) => word.Text.Normalize(NormalizationForm.FormKC).Replace('\u00B7', '・');

    /// <summary>某個高度以下，橫跨大部分頁寬的水平線數量。</summary>
    private static int WritingLinesBelow(Page page, double y) =>
        page.Paths.Select(p => p.GetBoundingRectangle()).Count(r => r is { } line && line.Top < y && line.Height < 2 && line.Width > page.Width / 2);

    /// <summary>課文（不含標題），有底線的連續文字以 [ ] 包起來，空白略去。</summary>
    private static string UnderlinedTextOf(PdfDocument pdf) => Bracketed(pdf.GetPages().SelectMany(page =>
    {
        // 點線是由許多小點組成的一條路徑；實線或橫線不算
        var underlines = page.Paths.Where(p => p.Count > 5).Select(p => p.GetBoundingRectangle()).OfType<PdfRectangle>().Where(r => r.Height < 3).ToArray();
        return page.Letters.Where(l => Math.Abs(l.PointSize - 12.5) < 0.1).Select(l =>
        {
            var x = l.StartBaseLine.X + l.Width / 2;
            return (l.Value.Normalize(NormalizationForm.FormKC),
                underlines.Any(u => u.Left <= x && x <= u.Right && u.Top < l.StartBaseLine.Y && u.Bottom > l.StartBaseLine.Y - 7));
        });
    }));

    private static string Bracketed(IEnumerable<(string Text, bool Marked)> letters)
    {
        var result = new StringBuilder();
        var open = false;
        foreach (var (text, marked) in letters.Where(l => !string.IsNullOrWhiteSpace(l.Text)))
        {
            if (marked != open) result.Append(marked ? '[' : ']');
            open = marked;
            result.Append(text);
        }
        return result.Append(open ? "]" : "").ToString();
    }

    /// <summary>頁尾上方可以排內容的最低位置：頁尾文字往上 3 mm。</summary>
    private static double ContentBottom(Page page) => page.GetWords().Where(InFooter).Max(w => w.BoundingBox.Top) + Millimetres(3);

    private static IEnumerable<PdfRectangle> HorizontalLines(Page page) =>
        page.Paths.Select(p => p.GetBoundingRectangle()).OfType<PdfRectangle>().Where(r => r.Height < 2 && r.Width > 20);

    private static PdfRectangle WordAt(Page page, string word) => page.GetWords().First(w => Text(w) == word).BoundingBox;

    /// <summary>把 cloudberry-garden 的 Level 1 課文換成指定的虛構段落；單字表不變。</summary>
    private void OverrideText(params string[] paragraphs) =>
        _factory.Origin.Override("2612/261210-cloudberry-garden-1.html",
            $"<html><body><div id=\"primary\"><article><p>{string.Join("<br><br>", paragraphs)}</p></article></div></body></html>");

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
