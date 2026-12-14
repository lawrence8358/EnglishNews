using EnglishNews.Core.Sync;

namespace EnglishNews.Worker;

/// <summary>排程對外的操作：查看與修改同步頻率、讓排程立刻觸發一次。</summary>
public interface ISyncSchedule
{
    /// <summary>目前使用的頻率。</summary>
    SyncSchedulePlan Plan { get; }

    /// <summary>目前使用的 Quartz cron 運算式。</summary>
    string CronExpression { get; }

    /// <summary>排程使用的時區 ID。</summary>
    string TimeZoneId { get; }

    /// <summary>下次排程觸發的時間；排程尚未啟動時為 null。</summary>
    DateTimeOffset? NextFireTime { get; }

    /// <summary>不等排程時間，讓排程立刻觸發一次同步（與時間到了觸發走同一條路）。</summary>
    Task TriggerNowAsync(CancellationToken cancellationToken);

    /// <summary>把頻率存進資料庫並讓排程立即改用新頻率（不必重啟站台）；進行中的同步不受影響。</summary>
    Task UpdateAsync(SyncSchedulePlan plan, CancellationToken cancellationToken);
}
