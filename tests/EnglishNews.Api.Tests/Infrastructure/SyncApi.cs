using System.Net;
using System.Net.Http.Json;
using EnglishNews.Web.Api;

namespace EnglishNews.Api.Tests.Infrastructure;

/// <summary>測試用的同步 API 小工具：觸發同步並等它結束。</summary>
public static class SyncApi
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>POST /api/sync，必須被接受（202），回傳同步紀錄編號。</summary>
    public static async Task<int> StartAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/sync", null, Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<SyncStartedResponse>(Ct);
        return body!.RunId;
    }

    /// <summary>輪詢 GET /api/sync/runs/{id} 直到不是 Running。</summary>
    public static async Task<SyncRunResponse> WaitAsync(HttpClient client, int runId)
    {
        // 每新增一種練習，同步多抓一批頁面；請求間隔測試（100 ms × 數百個請求）要跑三十多秒，時限留足
        var deadline = DateTime.UtcNow.AddSeconds(120);
        while (true)
        {
            var run = await client.GetFromJsonAsync<SyncRunResponse>($"/api/sync/runs/{runId}", Ct);
            if (run!.Status != "Running") return run;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"同步 #{runId} 沒有在時限內結束");
            await Task.Delay(50, Ct);
        }
    }

    /// <summary>觸發一次同步並等它結束。</summary>
    public static async Task<SyncRunResponse> RunAsync(HttpClient client) => await WaitAsync(client, await StartAsync(client));

    public static async Task<List<LessonSummaryResponse>> LessonsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<LessonSummaryResponse>>("/api/lessons", Ct))!;

    public static async Task<List<SyncRunResponse>> RunsAsync(HttpClient client, int? limit = null) =>
        (await client.GetFromJsonAsync<List<SyncRunResponse>>(limit is null ? "/api/sync/runs" : $"/api/sync/runs?limit={limit}", Ct))!;
}
