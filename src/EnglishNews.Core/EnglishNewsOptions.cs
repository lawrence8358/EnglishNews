namespace EnglishNews.Core;

/// <summary>
/// 站台設定，對應設定檔的 <c>EnglishNews</c> 區段，也可用環境變數 <c>EnglishNews__DataRoot</c> 等覆寫。
/// </summary>
public sealed class EnglishNewsOptions
{
    public const string SectionName = "EnglishNews";

    /// <summary>所有執行期資料的根目錄；空白時使用容器的 /data 或使用者的本機應用程式資料夾。</summary>
    public string DataRoot { get; set; } = "";

    /// <summary>SQLite 資料庫檔案路徑，由資料根目錄推導。</summary>
    public string DatabasePath => Path.Combine(DataRoot, "database", "englishnews.db");

    /// <summary>媒體資料夾（MP3、圖片、PDF、原始 HTML），由資料根目錄推導。</summary>
    public string MediaPath => Path.Combine(DataRoot, "media");

    /// <summary>登入 cookie 的簽章金鑰資料夾。</summary>
    public string KeysPath => Path.Combine(DataRoot, "keys");

    internal static string DefaultDataRoot =>
        string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
            ? "/data"
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EnglishNews");

    /// <summary>原站網址。測試時以假的 HttpMessageHandler 取代，不會真的連線。</summary>
    public string OriginBaseUrl { get; set; } = "https://www.breakingnewsenglish.com/";
}
