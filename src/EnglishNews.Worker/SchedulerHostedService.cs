using System.Collections.Specialized;
using EnglishNews.Core.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Quartz.Impl;
using Quartz.Spi;

namespace EnglishNews.Worker;

/// <summary>
/// 排程主機：在同一個行程內啟動 Quartz.NET，依資料庫保存的同步頻率觸發同步
/// （資料庫沒有設定時用 <c>EnglishNews:Sync:Cron</c>，預設每天 06:00）；頻率修改後立即改排，不必重啟。
/// 不使用 Quartz 的 DI 套件：它把 ILoggerFactory 存在靜態欄位，同一個行程有多個主機（整合測試）時會互相干擾。
/// </summary>
internal sealed class SchedulerHostedService(
    WorkerStatus status,
    IServiceProvider services,
    IOptions<SyncOptions> syncOptions,
    ILogger<SchedulerHostedService> logger) : IHostedService, ISyncSchedule
{
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private IScheduler? _scheduler;
    private TimeZoneInfo _timeZone = TimeZoneInfo.Local;
    private volatile SyncSchedulePlan? _plan;

    public SyncSchedulePlan Plan => _plan ?? SyncSchedulePlan.FromCron(syncOptions.Value.Cron);

    public string CronExpression => Plan.Cron;

    public string TimeZoneId => _timeZone.Id;

    public DateTimeOffset? NextFireTime =>
        _scheduler?.GetTrigger(SyncJob.TriggerKey).GetAwaiter().GetResult()?.GetNextFireTimeUtc();

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var options = syncOptions.Value;
        _timeZone = string.IsNullOrWhiteSpace(options.TimeZone)
            ? TimeZoneInfo.Local
            : TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone);

        await using (var scope = services.CreateAsyncScope())
        {
            _plan = await scope.ServiceProvider.GetRequiredService<SyncScheduleStore>().LoadAsync(cancellationToken);
        }
        var plan = _plan;

        // Quartz 的排程器以名稱登記在行程層級，名稱要唯一
        var factory = new StdSchedulerFactory(new NameValueCollection
        {
            ["quartz.scheduler.instanceName"] = $"englishnews-{Guid.NewGuid():N}",
            ["quartz.threadPool.maxConcurrency"] = "1",
        });
        _scheduler = await factory.GetScheduler(cancellationToken);
        _scheduler.JobFactory = new ServiceProviderJobFactory(services);

        var job = JobBuilder.Create<SyncJob>().WithIdentity(SyncJob.Key).StoreDurably().Build();
        var trigger = BuildTrigger(plan.Cron);
        await _scheduler.ScheduleJob(job, trigger, cancellationToken);
        await _scheduler.Start(cancellationToken);

        status.Set(true);
        logger.LogInformation("排程元件已啟動，同步排程 {Cron}（{TimeZone}），下次 {Next}",
            plan.Cron, _timeZone.Id, trigger.GetNextFireTimeUtc());
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        status.Set(false);
        if (_scheduler is not null) await _scheduler.Shutdown(waitForJobsToComplete: false, cancellationToken);
        logger.LogInformation("排程元件已停止");
    }

    private ITrigger BuildTrigger(string cron) => TriggerBuilder.Create()
        .ForJob(SyncJob.Key)
        .WithIdentity(SyncJob.TriggerKey)
        .WithCronSchedule(cron, builder => builder.InTimeZone(_timeZone).WithMisfireHandlingInstructionDoNothing())
        .Build();

    public async Task UpdateAsync(SyncSchedulePlan plan, CancellationToken cancellationToken)
    {
        var scheduler = _scheduler ?? throw new InvalidOperationException("排程尚未啟動");
        await _updateLock.WaitAsync(cancellationToken);
        try
        {
            // 先建好新的 trigger（cron 不合法會在這裡丟例外，資料庫與排程都維持原樣）
            var trigger = BuildTrigger(plan.Cron);

            await using (var scope = services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<SyncScheduleStore>().SaveAsync(plan, cancellationToken);
            }
            await scheduler.RescheduleJob(SyncJob.TriggerKey, trigger, cancellationToken);
            _plan = plan;
            logger.LogInformation("同步頻率已改為 {Cron}，下次 {Next}", plan.Cron, trigger.GetNextFireTimeUtc());
        }
        finally
        {
            _updateLock.Release();
        }
    }

    public async Task TriggerNowAsync(CancellationToken cancellationToken)
    {
        var scheduler = _scheduler ?? throw new InvalidOperationException("排程尚未啟動");
        await scheduler.TriggerJob(SyncJob.Key, cancellationToken);
    }

    /// <summary>從 DI 建立 job（每次執行一個 scope）。</summary>
    private sealed class ServiceProviderJobFactory(IServiceProvider services) : IJobFactory
    {
        private readonly Dictionary<IJob, AsyncServiceScope> _scopes = [];

        public IJob NewJob(TriggerFiredBundle bundle, IScheduler scheduler)
        {
            var scope = services.CreateAsyncScope();
            var job = (IJob)ActivatorUtilities.CreateInstance(scope.ServiceProvider, bundle.JobDetail.JobType);
            lock (_scopes) { _scopes[job] = scope; }
            return job;
        }

        public void ReturnJob(IJob job)
        {
            AsyncServiceScope scope;
            lock (_scopes)
            {
                if (!_scopes.Remove(job, out scope)) return;
            }
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
