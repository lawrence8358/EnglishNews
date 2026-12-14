using EnglishNews.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EnglishNews.Core.Sync;

/// <summary>同步觸發的結果：開始了哪一次同步，或因為已有同步在執行而被拒絕。</summary>
public sealed record SyncStart(int? RunId, Task Completion)
{
    public bool Started => RunId is not null;
}

/// <summary>
/// 同步的唯一入口：排程與 API 的「立即同步」都經由這裡，同一時間只允許一個同步執行；
/// 已有同步在跑時再觸發會被拒絕（不排隊）。同步在背景執行，生命週期跟著站台。
/// </summary>
public sealed class SyncCoordinator(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    TimeProvider time,
    ILogger<SyncCoordinator> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>目前是否有同步在執行。</summary>
    public bool IsRunning => _gate.CurrentCount == 0;

    /// <summary>
    /// 嘗試開始一次同步：建立同步紀錄後在背景執行，立刻回傳紀錄編號；已有同步在跑時回傳未開始。
    /// </summary>
    public Task<SyncStart> TryStartAsync(SyncTrigger trigger, CancellationToken cancellationToken) =>
        StartAsync(trigger, targetMonth: null, cancellationToken);

    /// <summary>
    /// 嘗試開始補抓指定月份（<paramref name="month"/> 為該月 1 日）的舊課程；與一般同步共用同一把鎖，互斥。
    /// </summary>
    public Task<SyncStart> TryStartBackfillAsync(DateOnly month, CancellationToken cancellationToken) =>
        StartAsync(SyncTrigger.Backfill, MonthArchive.Format(month), cancellationToken);

    private async Task<SyncStart> StartAsync(SyncTrigger trigger, string? targetMonth, CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            logger.LogInformation("已有同步在執行，略過這次{Trigger}觸發", trigger);
            return new SyncStart(null, Task.CompletedTask);
        }

        int runId;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
            var run = new SyncRun { Trigger = trigger, Status = SyncRunStatus.Running, StartedAt = time.GetUtcNow().UtcDateTime, TargetMonth = targetMonth };
            db.SyncRuns.Add(run);
            await db.SaveChangesAsync(cancellationToken);
            runId = run.Id;
        }
        catch
        {
            _gate.Release();
            throw;
        }

        logger.LogInformation("同步 #{RunId} 開始（{Trigger}）", runId, trigger);
        var completion = Task.Run(() => ExecuteAsync(runId), CancellationToken.None);
        return new SyncStart(runId, completion);
    }

    private async Task ExecuteAsync(int runId)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var runner = scope.ServiceProvider.GetRequiredService<SyncRunner>();
            await runner.RunAsync(runId, lifetime.ApplicationStopping);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "同步 #{RunId} 無法完成", runId);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 站台啟動時呼叫：上次關閉時還在「執行中」的同步已經不會繼續，標成失敗。
    /// </summary>
    internal static async Task MarkInterruptedRunsAsync(EnglishNewsDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var stale = await db.SyncRuns.Where(r => r.Status == SyncRunStatus.Running).ToListAsync(cancellationToken);
        foreach (var run in stale)
        {
            run.Status = SyncRunStatus.Failed;
            run.FinishedAt ??= time.GetUtcNow().UtcDateTime;
            run.Failures.Add(new SyncFailure { Item = "同步", Reason = "站台重新啟動，同步中斷" });
        }
        if (stale.Count > 0) await db.SaveChangesAsync(cancellationToken);
    }
}
