using System.Reflection;
using EnglishNews.Core.Data;
using EnglishNews.Worker;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

public sealed record HealthResponse(string Status, string Database, string Worker, string Version);

public static class HealthEndpoints
{
    private static readonly string Version = typeof(HealthEndpoints).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";

    /// <summary>GET /api/health：回報 API、資料庫（含 migration 是否套用完成）與排程元件的狀態。</summary>
    public static RouteGroupBuilder MapHealth(this RouteGroupBuilder api)
    {
        api.MapGet("/health", async (EnglishNewsDbContext db, IWorkerStatus worker, CancellationToken ct) =>
        {
            var databaseOk = await IsDatabaseReadyAsync(db, ct);
            var workerOk = worker.IsRunning;

            var body = new HealthResponse(
                Status: databaseOk && workerOk ? "ok" : "degraded",
                Database: databaseOk ? "ok" : "error",
                Worker: workerOk ? "running" : "stopped",
                Version: Version);

            return databaseOk && workerOk
                ? Results.Ok(body)
                : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous(); // 反向代理／監控用的健康檢查，不含課程內容
        return api;
    }

    private static async Task<bool> IsDatabaseReadyAsync(EnglishNewsDbContext db, CancellationToken ct)
    {
        try
        {
            return await db.Database.CanConnectAsync(ct)
                && !(await db.Database.GetPendingMigrationsAsync(ct)).Any();
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
