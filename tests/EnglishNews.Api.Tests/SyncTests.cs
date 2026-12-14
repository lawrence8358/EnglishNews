using System.Net;
using System.Threading.Channels;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Core.Data;
using EnglishNews.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// RSS 同步（#4）：觸發同步 → 呼叫 API → 檢查回傳。假原站先讀虛構樣本 <c>tests/fixtures/source-site</c>
/// （RSS 有 10 課加 3 則姊妹站宣傳，收錄其中兩課的主課程頁），其餘 8 課的主課程頁讀 <c>Samples/sync-origin</c> 的手寫最小版本。
/// </summary>
public sealed class SyncTests : IDisposable
{
    private const string GardenPage = "2612/261210-cloudberry-garden.html";
    private const string FoxPage = "2612/261207-clockwork-fox.html";
    private const string PennyCoin = "2611/261123-copper-bells.html";
    private const string Gta6 = "2611/261119-paper-boat-6.html";
    private const string Rss = "breakingnewsenglish";

    private static readonly string[] LessonPages =
    [
        GardenPage, FoxPage, "2612/261203-moonlit-kites.html", "2611/261130-velvet-bridge.html",
        "2611/261126-pocket-orchard.html", PennyCoin, Gta6, "2611/261116-marble-library.html",
        "2611/261112-sunflower-tram.html", "2611/261109-starlight-soup.html",
    ];

    private static readonly string[] Slugs =
    [
        "cloudberry-garden", "clockwork-fox", "moonlit-kites", "velvet-bridge", "pocket-orchard",
        "copper-bells", "paper-boat-6", "marble-library", "sunflower-tram", "starlight-soup",
    ];

    private static readonly string FixturesRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site");
    private static readonly string SupplementRoot = Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin");

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([FixturesRoot, SupplementRoot]).Alias(Rss, "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task 同步後課程清單只有真正的課程_宣傳項目被過濾()
    {
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        Assert.Equal("Manual", run.Trigger);
        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(10, run.NewLessonCount);
        Assert.Empty(run.Failures);
        Assert.NotNull(run.FinishedAt);

        var lessons = await LessonsAsync(client);
        Assert.Equal(Slugs, lessons.Select(l => l.Slug));
        Assert.DoesNotContain(lessons, l => l.Title.Contains("ESL", StringComparison.Ordinal) || l.Title.StartsWith("...", StringComparison.Ordinal));

        var garden = lessons[0];
        Assert.Equal(new DateOnly(2026, 12, 10), garden.Date);
        Assert.Equal("Cloudberry opens a rooftop garden", garden.Title);
        Assert.Equal("A rooftop greenhouse welcomes visitors with blue watering cans.", garden.Summary);
    }

    [Fact]
    public async Task 依網址規則判斷_Easier_與_Harder()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);

        var difficulty = (await LessonsAsync(client)).ToDictionary(l => l.Slug, l => l.Difficulty);

        Assert.Equal("Easier", difficulty["cloudberry-garden"]); // 真實主課程頁：連到 -0/-1/-2，本頁為 Level 3
        Assert.Equal("Harder", difficulty["clockwork-fox"]); // 真實主課程頁：連到 -4/-5，本頁為 Level 6
        Assert.Equal("Harder", difficulty["copper-bells"]);
        Assert.Equal("Easier", difficulty["paper-boat-6"]); // slug 以 -6 結尾，不能被當成 Level 6 後綴
        Assert.Equal(5, difficulty.Values.Count(d => d == "Easier"));
        Assert.Equal(5, difficulty.Values.Count(d => d == "Harder"));
    }

    [Fact]
    public async Task 每課主課程頁的原始_HTML_保存在本機()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);

        foreach (var page in LessonPages)
        {
            var saved = Path.Combine(_factory.MediaPath, "raw", page.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(saved), $"{page} 應保存在 {saved}");
            Assert.Equal(
                await File.ReadAllBytesAsync(SampleFile(page), Ct),
                await File.ReadAllBytesAsync(saved, Ct));
        }
    }

    [Fact]
    public async Task 再次同步不重複建立課程也不重抓頁面()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);

        var second = await RunAsync(client);

        Assert.Equal("Succeeded", second.Status);
        Assert.Equal(0, second.NewLessonCount);
        Assert.Equal(10, (await LessonsAsync(client)).Count);
        Assert.Equal(2, _factory.Origin.CountRequests(Rss)); // RSS 每次都要重讀
        Assert.All(LessonPages, page => Assert.Equal(1, _factory.Origin.CountRequests(page)));
    }

    [Fact]
    public async Task 已保存的頁面不重抓_課程從本機的原始_HTML_重建()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);

        // 模擬課程資料遺失（例如解析器修正後要重建），但原始 HTML 還在
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
            await db.Lessons.ExecuteDeleteAsync(Ct);
        }

        var run = await RunAsync(client);

        Assert.Equal(10, run.NewLessonCount);
        Assert.Equal(10, (await LessonsAsync(client)).Count);
        Assert.All(LessonPages, page => Assert.Equal(1, _factory.Origin.CountRequests(page)));
    }

    [Fact]
    public async Task 原站暫時性失敗時重試後成功()
    {
        _factory.Origin.FailNext(PennyCoin, times: 2);
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(10, run.NewLessonCount);
        Assert.Equal(3, _factory.Origin.CountRequests(PennyCoin)); // 兩次 503 之後第三次成功
        Assert.Contains(await LessonsAsync(client), l => l.Slug == "copper-bells");
    }

    [Fact]
    public async Task 重試用完仍失敗時寫入同步紀錄且不中斷其他課程()
    {
        _factory.Origin.FailNext(PennyCoin, times: 100);
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        Assert.Equal("CompletedWithErrors", run.Status);
        Assert.Equal(9, run.NewLessonCount);
        var failure = Assert.Single(run.Failures);
        Assert.Equal(PennyCoin, failure.Item);
        Assert.Contains("503", failure.Reason);
        Assert.Contains("已嘗試 3 次", failure.Reason);
        Assert.Equal(3, _factory.Origin.CountRequests(PennyCoin));
        Assert.Equal(Slugs.Where(s => s != "copper-bells"), (await LessonsAsync(client)).Select(l => l.Slug));

        // 原站恢復後，下次同步補上失敗的那一課
        _factory.Origin.FailNext(PennyCoin, times: 0);
        var next = await RunAsync(client);
        Assert.Equal("Succeeded", next.Status);
        Assert.Equal(1, next.NewLessonCount);
    }

    [Fact]
    public async Task RSS_讀不到時整次同步失敗並記錄原因()
    {
        _factory.Origin.FailNext(Rss, times: 100, HttpStatusCode.BadGateway);
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        Assert.Equal("Failed", run.Status);
        var failure = Assert.Single(run.Failures);
        Assert.Equal("https://feeds.feedburner.com/breakingnewsenglish", failure.Item);
        Assert.Contains("502", failure.Reason);
        Assert.Empty(await LessonsAsync(client));
    }

    [Fact]
    public async Task 不可重試的錯誤不重試()
    {
        _factory.Origin.FailNext(Gta6, times: 100, HttpStatusCode.NotFound);
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        var failure = Assert.Single(run.Failures);
        Assert.Equal(Gta6, failure.Item);
        Assert.Contains("404", failure.Reason);
        Assert.Equal(1, _factory.Origin.CountRequests(Gta6));
    }

    [Fact]
    public async Task 請求間隔可設定_兩次請求之間至少相隔設定的時間()
    {
        var interval = TimeSpan.FromMilliseconds(100);
        var time = new FetchTimeProvider();
        using var factory = new TestApiFactory
        {
            Time = time,
            Origin = new FakeOriginHandler([FixturesRoot, SupplementRoot]).Alias(Rss, "rss/breakingnewsenglish.xml"),
        };
        factory.Settings["EnglishNews:Fetch:RequestInterval"] = interval.ToString();
        var client = await factory.CreateAdminClientAsync();

        // 讓真正的同步 API、抓取器與節流器使用同一個受控時鐘。
        // 只有節流器建立計時器後才推進到到期時間；請求傳遞途中時鐘不前進，避免把排程延遲誤認為間隔不足。
        var runId = await StartAsync(client);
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
        // RSS ＋ 10 個主課程頁 ＋ 10 個 -r.html ＋ 其他 Level 頁（5 個 Easier 課各 -0/-1/-2、5 個 Harder 課各 -4/-5）；
        // 主課程頁就是 Level 3／6，已保存不重抓
        // 兩課虛構樣本另抓 Vocabulary 配對答案 PDF，亦必須遵守節流；再加每課的聽力頁、6 個 MP3 與 1 張課程圖片（#7）
        // 其他難度的聽力頁（Easier 課 -0l/-1l/-2l、Harder 課 -4l/-5l）各一頁與各 5 個 MP3
        // 每課各練習頁（原站沒有的頁回 404 也算一次請求）
        // 拼字與聽寫（#13）：兩課虛構樣本另有 10 個單句聽寫頁（樣本只存了第 1 句，其餘 404 也算一次請求）、10 個單句 MP3 與 1 個拼字 MP3
        Assert.Equal(1 + 10 + 10 + 5 * 3 + 5 * 2 + 2 + 10 * (1 + 6 + 1) + (5 * 3 + 5 * 2) * (1 + 5) + 10 * EnglishNews.Core.Exercises.ExerciseKinds.All.Count + 2 * (10 + 10 + 1), times.Count);
        for (var i = 1; i < times.Count; i++)
        {
            var elapsed = time.GetElapsedTime(times[i - 1], times[i]);
            Assert.True(elapsed >= interval,
                $"第 {i} 與第 {i + 1} 個請求只相隔 {elapsed.TotalMilliseconds} ms");
        }
    }

    /// <summary>只在抓取器等待時推進虛擬時間；不依賴 OS 計時器精度或系統時鐘校正。</summary>
    internal sealed class FetchTimeProvider() : FakeTimeProvider(DateTimeOffset.UtcNow)
    {
        public Channel<TimeSpan> Delays { get; } = Channel.CreateUnbounded<TimeSpan>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            Delays.Writer.TryWrite(dueTime);
            return timer;
        }
    }

    [Fact]
    public async Task 同步執行中再觸發會被拒絕_不會同時跑兩個()
    {
        var gate = _factory.Origin.Hold(GardenPage);
        var client = await _factory.CreateAdminClientAsync();

        var runId = await StartAsync(client);
        await WaitUntilAsync(() => _factory.Origin.CountRequests(GardenPage) == 1);

        // 手動再觸發：409
        var again = await client.PostAsync("/api/sync", null, Ct);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // 排程在這時觸發：略過，不會另開一次同步
        await _factory.Services.GetRequiredService<ISyncSchedule>().TriggerNowAsync(Ct);
        await Task.Delay(300, Ct);

        gate.SetResult();
        var run = await WaitAsync(client, runId);

        Assert.Equal("Succeeded", run.Status);
        Assert.Single(await RunsAsync(client));
        Assert.Equal(1, _factory.Origin.CountRequests(Rss));

        // 結束後可以再同步
        Assert.Equal("Succeeded", (await RunAsync(client)).Status);
    }

    [Fact]
    public async Task 排程依設定的頻率觸發同步服務()
    {
        _factory.Settings["EnglishNews:Sync:Cron"] = "0 30 7 * * ?";
        _ = _factory.CreateClient();

        var schedule = _factory.Services.GetRequiredService<ISyncSchedule>();
        Assert.Equal("0 30 7 * * ?", schedule.CronExpression);
        var next = Assert.NotNull(schedule.NextFireTime);
        Assert.Equal(30, next.ToLocalTime().Minute);
        Assert.Equal(7, next.ToLocalTime().Hour);

        // 不等真實時間：直接讓排程觸發一次
        await schedule.TriggerNowAsync(Ct);
        var client = await _factory.CreateAdminClientAsync();
        await WaitUntilAsync(async () => (await RunsAsync(client)).Any(r => r.Status != "Running"));

        var run = Assert.Single(await RunsAsync(client));
        Assert.Equal("Scheduled", run.Trigger);
        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(10, run.NewLessonCount);
    }

    [Fact]
    public async Task 同步紀錄_API_回傳最近的紀錄與失敗原因()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client); // #1 成功
        _factory.Origin.FailNext(Rss, times: 100);
        await RunAsync(client); // #2 RSS 失敗
        _factory.Origin.FailNext(Rss, times: 0);
        await RunAsync(client); // #3 成功（沒有新課）

        var runs = await RunsAsync(client);
        Assert.Equal(3, runs.Count);
        Assert.True(runs[0].Id > runs[1].Id && runs[1].Id > runs[2].Id, "應由新到舊排序");
        Assert.Equal(["Succeeded", "Failed", "Succeeded"], runs.Select(r => r.Status));
        Assert.Equal([0, 0, 10], runs.Select(r => r.NewLessonCount));
        Assert.Contains("503", Assert.Single(runs[1].Failures).Reason);
        Assert.All(runs, r => Assert.True(r.FinishedAt >= r.StartedAt));

        var latest = await RunsAsync(client, limit: 1);
        Assert.Equal(runs[0].Id, Assert.Single(latest).Id);
    }

    /// <summary>假原站實際回傳的樣本檔（虛構樣本優先）。</summary>
    private static string SampleFile(string page)
    {
        var real = Path.Combine(FixturesRoot, page);
        return File.Exists(real) ? real : Path.Combine(SupplementRoot, page);
    }

    private static async Task WaitUntilAsync(Func<bool> condition) => await WaitUntilAsync(() => Task.FromResult(condition()));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("等待條件逾時");
            await Task.Delay(50, Ct);
        }
    }
}
