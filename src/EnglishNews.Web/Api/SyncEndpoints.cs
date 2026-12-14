using EnglishNews.Core.Data;
using EnglishNews.Core.Sync;
using EnglishNews.Worker;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

public sealed record SyncStartedResponse(int RunId);

public sealed record SyncRejectedResponse(string Message);

public sealed record SyncFailureResponse(string Item, string Reason);

public sealed record SyncRunResponse(
    int Id,
    string Trigger,
    string Status,
    DateTime StartedAt,
    DateTime? FinishedAt,
    int NewLessonCount,
    IReadOnlyList<SyncFailureResponse> Failures,
    string? TargetMonth = null);

/// <summary>目前的同步狀態：有沒有在跑、最近一次完成的同步、已下載的課程數（排程管理頁與側邊欄用）。</summary>
public sealed record SyncStatusResponse(bool Running, int? RunningRunId, SyncRunResponse? LastRun, int LessonCount);

/// <summary>
/// 同步頻率。<c>Kind</c> 為 <c>Daily</c>（<c>Time</c> 為 HH:mm）、<c>EveryHours</c>（<c>EveryHours</c> 為小時數）
/// 或 <c>Custom</c>（只來自設定檔的 cron，不能由管理頁修改）。<c>NextFireTime</c> 為下次觸發的時間（UTC）。
/// </summary>
public sealed record SyncScheduleResponse(
    string Kind,
    string? Time,
    int? EveryHours,
    string Cron,
    string TimeZone,
    DateTimeOffset? NextFireTime,
    IReadOnlyList<int> AllowedEveryHours);

public sealed record BackfillRequest(string? Month);

public sealed record SyncScheduleRequest(string? Kind, string? Time, int? EveryHours);

public sealed record ApiErrorResponse(string Message);

public static class SyncEndpoints
{
    public static RouteGroupBuilder MapSync(this RouteGroupBuilder api)
    {
        // 同步與排程管理只給管理員：沒登入 401、只有家人身分 403
        var sync = api.MapGroup("/sync").RequireAdmin();

        // POST /api/sync：立即同步。在背景執行，回 202 與同步紀錄編號；已有同步在跑時回 409。
        sync.MapPost("/", async (SyncCoordinator coordinator, CancellationToken ct) =>
        {
            var start = await coordinator.TryStartAsync(SyncTrigger.Manual, ct);
            return start.RunId is { } runId
                ? Results.Accepted($"/api/sync/runs/{runId}", new SyncStartedResponse(runId))
                : Results.Conflict(new SyncRejectedResponse("已有同步正在執行，請等它完成後再試"));
        });

        // POST /api/sync/backfill：補抓指定月份（{ "month": "2026-11" }）的舊課程，沿用同步流程，紀錄標示為「補抓」。
        // 月份不合法或還沒到回 400；與一般同步互斥，已有同步在跑時回 409；否則在背景執行，回 202 與同步紀錄編號。
        sync.MapPost("/backfill", async (BackfillRequest request, SyncCoordinator coordinator, TimeProvider time, CancellationToken ct) =>
        {
            if (!MonthArchive.TryParse(request.Month, time, out var month, out var error))
            {
                return Results.BadRequest(new ApiErrorResponse(error));
            }
            var start = await coordinator.TryStartBackfillAsync(month, ct);
            return start.RunId is { } runId
                ? Results.Accepted($"/api/sync/runs/{runId}", new SyncStartedResponse(runId))
                : Results.Conflict(new SyncRejectedResponse("已有同步正在執行，請等它完成後再試"));
        });

        // GET /api/sync/runs?limit=20：最近的同步紀錄（新到舊），含失敗項目與原因
        sync.MapGet("/runs", async (EnglishNewsDbContext db, int? limit, CancellationToken ct) =>
        {
            var take = Math.Clamp(limit ?? 20, 1, 100);
            var runs = await db.SyncRuns.AsNoTracking()
                .Include(r => r.Failures)
                .OrderByDescending(r => r.Id)
                .Take(take)
                .ToListAsync(ct);
            return Results.Ok(runs.Select(ToResponse));
        });

        // GET /api/sync/runs/{id}：單一次同步紀錄
        sync.MapGet("/runs/{id:int}", async (EnglishNewsDbContext db, int id, CancellationToken ct) =>
        {
            var run = await db.SyncRuns.AsNoTracking().Include(r => r.Failures).SingleOrDefaultAsync(r => r.Id == id, ct);
            return run is null ? Results.NotFound() : Results.Ok(ToResponse(run));
        });

        // GET /api/sync/status：目前是否在同步、最近一次完成的同步、已下載課程數
        sync.MapGet("/status", async (EnglishNewsDbContext db, SyncCoordinator coordinator, CancellationToken ct) =>
        {
            var running = coordinator.IsRunning;
            var runningRunId = running
                ? await db.SyncRuns.AsNoTracking().Where(r => r.Status == SyncRunStatus.Running)
                    .OrderByDescending(r => r.Id).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct)
                : null;
            var last = await db.SyncRuns.AsNoTracking().Include(r => r.Failures)
                .Where(r => r.Status != SyncRunStatus.Running)
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct);
            var lessonCount = await db.Lessons.CountAsync(ct);
            return Results.Ok(new SyncStatusResponse(running, runningRunId, last is null ? null : ToResponse(last), lessonCount));
        });

        // GET /api/sync/schedule：目前的同步頻率與下次觸發時間
        sync.MapGet("/schedule", (ISyncSchedule schedule) => Results.Ok(ToResponse(schedule)));

        // PUT /api/sync/schedule：修改同步頻率。存進資料庫並讓排程立即改用新頻率，不需重啟。
        sync.MapPut("/schedule", async (SyncScheduleRequest request, ISyncSchedule schedule, CancellationToken ct) =>
        {
            if (!SyncSchedulePlan.TryCreate(request.Kind, request.Time, request.EveryHours, out var plan, out var error))
            {
                return Results.BadRequest(new ApiErrorResponse(error));
            }
            await schedule.UpdateAsync(plan, ct);
            return Results.Ok(ToResponse(schedule));
        });

        return api;
    }

    private static SyncScheduleResponse ToResponse(ISyncSchedule schedule)
    {
        var plan = schedule.Plan;
        return new SyncScheduleResponse(
            plan.Kind.ToString(),
            plan.Time?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            plan.EveryHours,
            plan.Cron,
            schedule.TimeZoneId,
            schedule.NextFireTime,
            SyncSchedulePlan.AllowedEveryHours);
    }

    private static SyncRunResponse ToResponse(SyncRun run) => new(
        run.Id,
        run.Trigger.ToString(),
        run.Status.ToString(),
        run.StartedAt,
        run.FinishedAt,
        run.NewLessonCount,
        [.. run.Failures.OrderBy(f => f.Id).Select(f => new SyncFailureResponse(f.Item, f.Reason))],
        run.TargetMonth);
}
