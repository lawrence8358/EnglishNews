using EnglishNews.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnglishNews.Core.Sync;

/// <summary>
/// 同步頻率的保存：頻率存在資料庫（<see cref="AppSetting"/>），修改後下次啟動也沿用；
/// 資料庫還沒有設定時，用設定檔的 <see cref="SyncOptions.Cron"/> 當預設值。
/// </summary>
public sealed class SyncScheduleStore(EnglishNewsDbContext db, IOptions<SyncOptions> options)
{
    public const string SettingKey = "sync.schedule";

    public async Task<SyncSchedulePlan> LoadAsync(CancellationToken cancellationToken)
    {
        var setting = await db.AppSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Key == SettingKey, cancellationToken);
        return SyncSchedulePlan.Deserialize(setting?.Value) ?? SyncSchedulePlan.FromCron(options.Value.Cron);
    }

    public async Task SaveAsync(SyncSchedulePlan plan, CancellationToken cancellationToken)
    {
        var setting = await db.AppSettings.SingleOrDefaultAsync(s => s.Key == SettingKey, cancellationToken);
        if (setting is null) db.AppSettings.Add(new AppSetting { Key = SettingKey, Value = plan.Serialize() });
        else setting.Value = plan.Serialize();
        await db.SaveChangesAsync(cancellationToken);
    }
}
