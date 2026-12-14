namespace EnglishNews.Core.Http;

/// <summary>
/// 連原站用的具名 HttpClient。所有對原站的請求都必須經由它，
/// 測試才能用 <c>ConfigurePrimaryHttpMessageHandler</c> 換成假原站，不會真的連網。
/// </summary>
public static class OriginHttpClient
{
    public const string Name = "origin";
}
