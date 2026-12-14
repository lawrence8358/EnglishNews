using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Core.Sync;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 補抓指定月份的舊課程（#21）：假原站與 <see cref="SyncTests"/> 相同（虛構樣本＋補充樣本），
/// 原站的封存頁是四個月一頁的區間頁；2611、2612 兩個月都在 <c>Samples/sync-origin/2611-2702.html</c>
/// （由 <c>scripts/generate-fictional-fixtures.py</c> 產生，頁內另有 2701 的課程，驗證只留目標月份）。
/// </summary>
public sealed class BackfillTests : IDisposable
{
    private const string ArchivePage = "2611-2702.html";
    private const string Rss = "breakingnewsenglish";
    private const string TramPage = "2611/261112-sunflower-tram.html";

    private static readonly string FixturesRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site");
    private static readonly string SupplementRoot = Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin");

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([FixturesRoot, SupplementRoot]).Alias(Rss, "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    private static async Task<HttpResponseMessage> PostBackfillAsync(HttpClient client, string? month) =>
        await client.PostAsJsonAsync("/api/sync/backfill", new { month }, Ct);

    private static async Task<SyncRunResponse> BackfillAsync(HttpClient client, string month)
    {
        var response = await PostBackfillAsync(client, month);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var started = await response.Content.ReadFromJsonAsync<SyncStartedResponse>(Ct);
        return await WaitAsync(client, started!.RunId);
    }

    [Fact]
    public async Task 補抓指定月份_新增該月課程_紀錄為補抓()
    {
        var client = await _factory.CreateAdminClientAsync();

        var run = await BackfillAsync(client, "2026-11");

        Assert.Equal("Backfill", run.Trigger);
        Assert.Equal("2026-11", run.TargetMonth);
        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(7, run.NewLessonCount);
        Assert.Empty(run.Failures);

        var lessons = await LessonsAsync(client);
        Assert.Equal(
            ["velvet-bridge", "pocket-orchard", "copper-bells", "paper-boat-6", "marble-library", "sunflower-tram", "starlight-soup"],
            lessons.Select(l => l.Slug));
        // 標題取區間頁的連結文字；各難度頁的連結不會被當成另一課
        Assert.Equal("A sunflower tram carries sleepy bees", lessons.Single(l => l.Slug == "sunflower-tram").Title);
        Assert.Equal("Easier", lessons.Single(l => l.Slug == "paper-boat-6").Difficulty);
        Assert.Equal("Harder", lessons.Single(l => l.Slug == "copper-bells").Difficulty);
        // 只抓區間頁與該月課程，沒有碰別的月份、也沒有讀 RSS
        Assert.Equal(1, _factory.Origin.CountRequests(ArchivePage));
        // 區間頁也列了 12 月與 2701 的課程，但都沒有抓
        Assert.Equal(0, _factory.Origin.CountRequests("2612/261210-cloudberry-garden.html"));
        Assert.Equal(0, _factory.Origin.CountRequests("2701/270105-elsewhere-lantern.html"));
        Assert.Equal(0, _factory.Origin.CountRequests(Rss));
    }

    [Fact]
    public async Task 補抓只新增尚未存在的課程_已有的不重抓()
    {
        var client = await _factory.CreateAdminClientAsync();
        // 一般同步已把 RSS 的十課（含 11 月七課）抓完
        Assert.Equal(10, (await RunAsync(client)).NewLessonCount);
        var tramFetches = _factory.Origin.CountRequests(TramPage);
        var requestsBefore = _factory.Origin.Requests.Count;

        var run = await BackfillAsync(client, "2026-11");

        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(0, run.NewLessonCount);
        Assert.Equal(10, (await LessonsAsync(client)).Count);
        Assert.Equal(tramFetches, _factory.Origin.CountRequests(TramPage));
        // 只多了封存區間頁這一個請求
        Assert.Equal(requestsBefore + 1, _factory.Origin.Requests.Count);
        Assert.Equal(1, _factory.Origin.CountRequests(ArchivePage));
    }

    [Fact]
    public async Task 補抓後再一般同步_只補還沒有的課程()
    {
        var client = await _factory.CreateAdminClientAsync();
        Assert.Equal(7, (await BackfillAsync(client, "2026-11")).NewLessonCount);

        var run = await RunAsync(client);

        Assert.Equal("Manual", run.Trigger);
        Assert.Null(run.TargetMonth);
        Assert.Equal(3, run.NewLessonCount);
        Assert.Equal(1, _factory.Origin.CountRequests(TramPage));
        Assert.Equal(10, (await LessonsAsync(client)).Count);

        var runs = await RunsAsync(client);
        Assert.Equal(["Manual", "Backfill"], runs.Select(r => r.Trigger));
    }

    [Fact]
    public async Task 補抓與一般同步互斥_同時只跑一個()
    {
        var client = await _factory.CreateAdminClientAsync();

        // 補抓在跑時：立即同步與再次補抓都被拒絕
        var gate = _factory.Origin.Hold(TramPage);
        var backfill = await PostBackfillAsync(client, "2026-11");
        Assert.Equal(HttpStatusCode.Accepted, backfill.StatusCode);
        var runId = (await backfill.Content.ReadFromJsonAsync<SyncStartedResponse>(Ct))!.RunId;
        await WaitUntilAsync(() => _factory.Origin.CountRequests(TramPage) == 1);

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/sync", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostBackfillAsync(client, "2026-12")).StatusCode);
        gate.SetResult();
        Assert.Equal("Succeeded", (await WaitAsync(client, runId)).Status);
        Assert.Single(await RunsAsync(client));

        // 一般同步在跑時：補抓被拒絕
        var gardenGate = _factory.Origin.Hold("2612/261210-cloudberry-garden.html");
        var syncId = await StartAsync(client);
        await WaitUntilAsync(() => _factory.Origin.CountRequests("2612/261210-cloudberry-garden.html") == 1);
        var rejected = await PostBackfillAsync(client, "2026-11");
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Contains("已有同步", (await rejected.Content.ReadFromJsonAsync<SyncRejectedResponse>(Ct))!.Message);
        gardenGate.SetResult();
        await WaitAsync(client, syncId);
        Assert.Equal(2, (await RunsAsync(client)).Count);

        // 結束後可以再補抓
        Assert.Equal("Succeeded", (await BackfillAsync(client, "2026-12")).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026")]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("2026-1")]
    [InlineData("11/2026")]
    [InlineData("abcd-ef")]
    [InlineData("1999-12")]
    public async Task 不合法的月份被拒絕並提示(string? month)
    {
        var client = await _factory.CreateAdminClientAsync();

        var response = await PostBackfillAsync(client, month);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(Ct);
        Assert.False(string.IsNullOrWhiteSpace(error!.Message));
        // 沒有開始任何同步，也沒有連原站
        Assert.Empty(await RunsAsync(client));
        Assert.Empty(_factory.Origin.Requests);
    }

    [Fact]
    public async Task 未來的月份被拒絕_本月可以()
    {
        var client = await _factory.CreateAdminClientAsync();
        var now = DateTime.Now;
        var next = new DateOnly(now.Year, now.Month, 1).AddMonths(1);

        var response = await PostBackfillAsync(client, MonthArchive.Format(next));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("還沒到", (await response.Content.ReadFromJsonAsync<ApiErrorResponse>(Ct))!.Message);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostBackfillAsync(client, "2999-01")).StatusCode);
        Assert.Empty(await RunsAsync(client));

        // 本月是合法的（假原站沒有這個月的區間頁，補抓失敗但有被接受並留下紀錄）
        var thisMonth = MonthArchive.Format(new DateOnly(now.Year, now.Month, 1));
        var accepted = await PostBackfillAsync(client, thisMonth);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        await WaitAsync(client, (await accepted.Content.ReadFromJsonAsync<SyncStartedResponse>(Ct))!.RunId);
    }

    [Fact]
    public async Task 封存區間頁抓不到_整次補抓失敗並記下原因()
    {
        var client = await _factory.CreateAdminClientAsync();

        var run = await BackfillAsync(client, "2024-05");

        Assert.Equal("Failed", run.Status);
        Assert.Equal("Backfill", run.Trigger);
        Assert.Equal(0, run.NewLessonCount);
        Assert.Contains(run.Failures, f => f.Reason.Contains("404", StringComparison.Ordinal));
        Assert.Empty(await LessonsAsync(client));
    }

    [Fact]
    public async Task 封存區間頁沒有任何目標月份的課程連結_紀錄為有失敗項目()
    {
        _factory.Origin.Override(ArchivePage, "<html><body><a href=\"https://example.com/\">promo</a></body></html>");
        var client = await _factory.CreateAdminClientAsync();

        var run = await BackfillAsync(client, "2026-11");

        Assert.Equal("CompletedWithErrors", run.Status);
        Assert.Equal(0, run.NewLessonCount);
        var failure = Assert.Single(run.Failures);
        Assert.Equal(ArchivePage, failure.Item);
    }

    [Fact]
    public async Task 補抓十二月_同一區間頁只留十二月的課程()
    {
        var client = await _factory.CreateAdminClientAsync();

        var run = await BackfillAsync(client, "2026-12");

        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(3, run.NewLessonCount);
        Assert.Equal(["cloudberry-garden", "clockwork-fox", "moonlit-kites"], (await LessonsAsync(client)).Select(l => l.Slug));
        Assert.Equal(1, _factory.Origin.CountRequests(ArchivePage));
    }

    [Fact]
    public async Task 補抓中單一課程失敗_其他課程照常完成()
    {
        _factory.Origin.Override(TramPage, "<html><body>壞掉的頁面</body></html>");
        var client = await _factory.CreateAdminClientAsync();

        var run = await BackfillAsync(client, "2026-11");

        Assert.Equal("CompletedWithErrors", run.Status);
        Assert.Equal(6, run.NewLessonCount);
        Assert.Contains(run.Failures, f => f.Item == TramPage);
        Assert.DoesNotContain(await LessonsAsync(client), l => l.Slug == "sunflower-tram");
    }

    [Fact]
    public async Task 補抓沿用節流_請求之間維持設定的間隔()
    {
        var interval = TimeSpan.FromMilliseconds(100);
        var time = new SyncTests.FetchTimeProvider();
        using var factory = new TestApiFactory
        {
            Time = time,
            Origin = new FakeOriginHandler([FixturesRoot, SupplementRoot]).Alias(Rss, "rss/breakingnewsenglish.xml"),
        };
        factory.Settings["EnglishNews:Fetch:RequestInterval"] = interval.ToString();
        var client = await factory.CreateAdminClientAsync();

        // 與一般同步的節流測試相同：受控時鐘只在節流器建立計時器後才推進，不受機器忙碌的排程抖動影響
        var response = await PostBackfillAsync(client, "2026-12");
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var runId = (await response.Content.ReadFromJsonAsync<SyncStartedResponse>(Ct))!.RunId;
        var run = WaitAsync(client, runId);
        var deadline = Task.Delay(TimeSpan.FromSeconds(30), Ct);
        while (!run.IsCompleted)
        {
            var next = time.Delays.Reader.ReadAsync(Ct).AsTask();
            var completed = await Task.WhenAny(run, next, deadline);
            Assert.NotSame(deadline, completed);
            if (completed == run) break;
            time.Advance(await next);
        }
        Assert.Equal("Succeeded", (await run).Status);

        var times = factory.Origin.RequestLog.Select(r => r.Timestamp).ToList();
        Assert.True(times.Count > 10);
        for (var i = 1; i < times.Count; i++)
        {
            var elapsed = time.GetElapsedTime(times[i - 1], times[i]);
            Assert.True(elapsed >= interval,
                $"第 {i} 與第 {i + 1} 個請求只相隔 {elapsed.TotalMilliseconds} ms");
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("等待條件逾時");
            await Task.Delay(50, Ct);
        }
    }
}
