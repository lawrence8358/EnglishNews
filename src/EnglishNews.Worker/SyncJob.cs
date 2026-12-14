using EnglishNews.Core.Data;
using EnglishNews.Core.Sync;
using Quartz;

namespace EnglishNews.Worker;

/// <summary>排程觸發的同步：交給 <see cref="SyncCoordinator"/>，已有同步在跑時這次略過。</summary>
[DisallowConcurrentExecution]
public sealed class SyncJob(SyncCoordinator coordinator) : IJob
{
    public static readonly JobKey Key = new("rss-sync");
    public static readonly TriggerKey TriggerKey = new("rss-sync-schedule");

    public async Task Execute(IJobExecutionContext context)
    {
        var start = await coordinator.TryStartAsync(SyncTrigger.Scheduled, context.CancellationToken);
        await start.Completion;
    }
}
