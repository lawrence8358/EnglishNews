using Microsoft.Extensions.DependencyInjection;

namespace EnglishNews.Worker;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 把排程元件以 hosted service 掛進目前的主機（與 Web 同一個行程，見 docs/adr/0001）：
    /// Quartz.NET 依 <c>EnglishNews:Sync:Cron</c>（預設每天 06:00）觸發同步。
    /// </summary>
    public static IServiceCollection AddEnglishNewsWorker(this IServiceCollection services)
    {
        services.AddSingleton<WorkerStatus>();
        services.AddSingleton<IWorkerStatus>(sp => sp.GetRequiredService<WorkerStatus>());
        services.AddSingleton<SchedulerHostedService>();
        services.AddSingleton<ISyncSchedule>(sp => sp.GetRequiredService<SchedulerHostedService>());
        services.AddHostedService(sp => sp.GetRequiredService<SchedulerHostedService>());
        return services;
    }
}
