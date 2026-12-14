using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Web.Api;
using EnglishNews.Worker;
using Microsoft.Extensions.DependencyInjection;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 排程管理（#9）：修改同步頻率（存資料庫、立即生效）、立即同步與執行中的狀態、同步狀態摘要（側邊欄用）。
/// 假原站與 <see cref="SyncTests"/> 相同：RSS 與兩課主課程頁讀虛構樣本，其餘課程讀手寫的最小版本。
/// </summary>
public sealed class ScheduleTests : IDisposable
{
    private const string GardenPage = "2612/261210-cloudberry-garden.html";
    private const string PennyCoin = "2611/261123-copper-bells.html";
    private const int LessonTotal = 10; // RSS 的真實課程數（不含姊妹站宣傳）

    private static readonly string FixturesRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site");
    private static readonly string SupplementRoot = Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin");

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([FixturesRoot, SupplementRoot]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    private static Task<HttpResponseMessage> PutScheduleAsync(HttpClient client, object body) =>
        client.PutAsJsonAsync("/api/sync/schedule", body, Ct);

    private static async Task<SyncScheduleResponse> GetScheduleAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<SyncScheduleResponse>("/api/sync/schedule", Ct))!;

    private static async Task<SyncStatusResponse> GetStatusAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<SyncStatusResponse>("/api/sync/status", Ct))!;

    [Fact]
    public async Task 沒有修改過時沿用設定檔的預設頻率()
    {
        var client = await _factory.CreateAdminClientAsync();

        var schedule = await GetScheduleAsync(client);

        Assert.Equal("Daily", schedule.Kind);
        Assert.Equal("06:00", schedule.Time);
        Assert.Null(schedule.EveryHours);
        Assert.Equal("0 0 6 * * ?", schedule.Cron);
        Assert.NotNull(schedule.NextFireTime);
        Assert.Contains(6, schedule.AllowedEveryHours);
    }

    [Fact]
    public async Task 修改每天幾點後_API_回傳新值且排程器以新設定排程()
    {
        var client = await _factory.CreateAdminClientAsync();

        var response = await PutScheduleAsync(client, new { kind = "Daily", time = "21:45" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<SyncScheduleResponse>(Ct);
        Assert.Equal("Daily", updated!.Kind);
        Assert.Equal("21:45", updated.Time);

        // 之後再讀也是新值
        Assert.Equal("21:45", (await GetScheduleAsync(client)).Time);

        // 排程器本身已改用新設定：下次觸發落在 21:45（排程時區的當地時間）
        var schedule = _factory.Services.GetRequiredService<ISyncSchedule>();
        Assert.Equal("0 45 21 * * ?", schedule.CronExpression);
        var next = Assert.NotNull(schedule.NextFireTime);
        var local = TimeZoneInfo.ConvertTime(next, TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZoneId));
        Assert.Equal((21, 45), (local.Hour, local.Minute));
        Assert.Equal(next, updated.NextFireTime);
    }

    [Fact]
    public async Task 修改為每隔幾小時後排程器改為整點對齊的間隔()
    {
        var client = await _factory.CreateAdminClientAsync();

        var response = await PutScheduleAsync(client, new { kind = "EveryHours", everyHours = 6 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<SyncScheduleResponse>(Ct);
        Assert.Equal("EveryHours", updated!.Kind);
        Assert.Equal(6, updated.EveryHours);
        Assert.Null(updated.Time);

        var schedule = _factory.Services.GetRequiredService<ISyncSchedule>();
        Assert.Equal("0 0 0/6 * * ?", schedule.CronExpression);
        var next = Assert.NotNull(schedule.NextFireTime);
        var local = TimeZoneInfo.ConvertTime(next, TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZoneId));
        Assert.Equal(0, local.Hour % 6);
        Assert.Equal(0, local.Minute);
        Assert.InRange(next - DateTimeOffset.UtcNow, TimeSpan.Zero, TimeSpan.FromHours(6) + TimeSpan.FromMinutes(1));
    }

    [Theory]
    [InlineData("Weekly", null, null)]
    [InlineData("Daily", null, null)]
    [InlineData("Daily", "25:00", null)]
    [InlineData("Daily", "6點", null)]
    [InlineData("EveryHours", null, null)]
    [InlineData("EveryHours", null, 5)]
    [InlineData("EveryHours", null, 0)]
    [InlineData("Custom", null, null)]
    public async Task 不合法的頻率被拒絕_原本的排程不變(string kind, string? time, int? everyHours)
    {
        var client = await _factory.CreateAdminClientAsync();
        var before = await GetScheduleAsync(client);

        var response = await PutScheduleAsync(client, new { kind, time, everyHours });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(Ct);
        Assert.False(string.IsNullOrWhiteSpace(error!.Message));
        var after = await GetScheduleAsync(client);
        Assert.Equal((before.Kind, before.Time, before.Cron, before.NextFireTime), (after.Kind, after.Time, after.Cron, after.NextFireTime));
    }

    [Fact]
    public async Task 頻率存在資料庫_站台重新啟動後沿用()
    {
        var root = Path.Combine(Path.GetTempPath(), "englishnews-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using (var first = TestApiFactory.OnExistingData(root))
            {
                var response = await PutScheduleAsync(await first.CreateAdminClientAsync(), new { kind = "EveryHours", everyHours = 12 });
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            using var second = TestApiFactory.OnExistingData(root);
            var schedule = await GetScheduleAsync(await second.CreateAdminClientAsync());

            Assert.Equal("EveryHours", schedule.Kind);
            Assert.Equal(12, schedule.EveryHours);
            Assert.Equal("0 0 0/12 * * ?", second.Services.GetRequiredService<ISyncSchedule>().CronExpression);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public async Task 設定檔的_cron_不是管理頁支援的樣式時顯示為自訂且仍照排程執行()
    {
        _factory.Settings["EnglishNews:Sync:Cron"] = "0 15 6 ? * MON";
        var client = await _factory.CreateAdminClientAsync();

        var schedule = await GetScheduleAsync(client);

        Assert.Equal("Custom", schedule.Kind);
        Assert.Equal("0 15 6 ? * MON", schedule.Cron);
        Assert.Null(schedule.Time);
        Assert.NotNull(schedule.NextFireTime);

        // 管理頁改成支援的頻率後，就改用新的
        await PutScheduleAsync(client, new { kind = "Daily", time = "08:00" });
        Assert.Equal("Daily", (await GetScheduleAsync(client)).Kind);
    }

    [Fact]
    public async Task 立即同步在紀錄中顯示為手動_並更新同步狀態摘要()
    {
        var client = await _factory.CreateAdminClientAsync();

        var empty = await GetStatusAsync(client);
        Assert.False(empty.Running);
        Assert.Null(empty.LastRun);
        Assert.Equal(0, empty.LessonCount);

        var run = await RunAsync(client);

        Assert.Equal("Manual", run.Trigger);
        Assert.Equal("Manual", (await RunsAsync(client))[0].Trigger);

        var status = await GetStatusAsync(client);
        Assert.False(status.Running);
        Assert.Null(status.RunningRunId);
        Assert.Equal(run.Id, status.LastRun!.Id);
        Assert.Equal(LessonTotal, status.LastRun.NewLessonCount);
        Assert.NotNull(status.LastRun.FinishedAt);
        Assert.Equal(LessonTotal, status.LessonCount);
    }

    [Fact]
    public async Task 同步執行中狀態顯示執行中_再按立即同步被擋下並提示()
    {
        var gate = _factory.Origin.Hold(GardenPage);
        var client = await _factory.CreateAdminClientAsync();

        var runId = await StartAsync(client);

        // 執行中：狀態摘要與紀錄清單都看得到
        var running = await GetStatusAsync(client);
        Assert.True(running.Running);
        Assert.Equal(runId, running.RunningRunId);
        Assert.Null(running.LastRun); // 還沒有完成過的同步
        var listed = Assert.Single(await RunsAsync(client));
        Assert.Equal("Running", listed.Status);
        Assert.Equal("Manual", listed.Trigger);
        Assert.Null(listed.FinishedAt);

        // 再按一次：409 與提示訊息，不會多出一筆紀錄
        var again = await client.PostAsync("/api/sync", null, Ct);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var rejected = await again.Content.ReadFromJsonAsync<SyncRejectedResponse>(Ct);
        Assert.Contains("已有同步正在執行", rejected!.Message);
        Assert.Single(await RunsAsync(client));

        gate.SetResult();
        await WaitAsync(client, runId);

        var done = await GetStatusAsync(client);
        Assert.False(done.Running);
        Assert.Equal(runId, done.LastRun!.Id);
    }

    [Fact]
    public async Task 有失敗項目的同步_狀態摘要帶出失敗原因()
    {
        _factory.Origin.FailNext(PennyCoin, times: 100, HttpStatusCode.NotFound);
        var client = await _factory.CreateAdminClientAsync();

        await RunAsync(client);

        var last = (await GetStatusAsync(client)).LastRun!;
        Assert.Equal("CompletedWithErrors", last.Status);
        Assert.Equal(LessonTotal - 1, last.NewLessonCount);
        var failure = Assert.Single(last.Failures);
        Assert.Equal(PennyCoin, failure.Item);
        Assert.Contains("404", failure.Reason);
    }
}
