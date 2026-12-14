namespace EnglishNews.Core.Data;

/// <summary>站台層級的鍵值設定（目前保存同步頻率，見 <c>SyncScheduleStore</c>）。</summary>
public sealed class AppSetting
{
    public required string Key { get; set; }
    public string Value { get; set; } = string.Empty;
}
