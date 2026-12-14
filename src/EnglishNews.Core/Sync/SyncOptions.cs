namespace EnglishNews.Core.Sync;

/// <summary>同步設定，對應設定檔的 <c>EnglishNews:Sync</c> 區段。</summary>
public sealed class SyncOptions
{
    public const string SectionName = "EnglishNews:Sync";

    /// <summary>原站的 RSS。</summary>
    public string RssUrl { get; set; } = "https://feeds.feedburner.com/breakingnewsenglish";

    /// <summary>
    /// 排程的預設 Quartz cron 運算式（秒 分 時 日 月 星期），預設每天 06:00 同步一次。
    /// 只在資料庫還沒有排程設定時使用；在排程管理頁修改頻率後，以資料庫保存的為準。
    /// </summary>
    public string Cron { get; set; } = "0 0 6 * * ?";

    /// <summary>cron 使用的時區（IANA 或 Windows 時區名稱）；空白表示主機的本地時區。</summary>
    public string? TimeZone { get; set; }
}
