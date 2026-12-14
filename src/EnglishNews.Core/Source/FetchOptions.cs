namespace EnglishNews.Core.Source;

/// <summary>
/// 來源抓取的節流與重試設定，對應設定檔的 <c>EnglishNews:Fetch</c> 區段
/// （環境變數例如 <c>EnglishNews__Fetch__RequestInterval=00:00:02</c>）。
/// </summary>
public sealed class FetchOptions
{
    public const string SectionName = "EnglishNews:Fetch";

    /// <summary>兩次對原站請求之間至少間隔多久。預設 2 秒；測試設為 0。</summary>
    public TimeSpan RequestInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>每個網址最多嘗試幾次（含第一次）。遇到暫時性錯誤才會重試。</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>重試的基本等待時間，之後每次加倍（指數退避）。測試設為 0。</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(2);
}
