using System.Net;
using EnglishNews.Core.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace EnglishNews.Api.Tests.Infrastructure;

/// <summary>
/// 整合測試用的站台：真的啟動 Web 主機，但
/// 1. 資料庫與媒體資料夾指向每個測試各自的暫存目錄（暫存 SQLite），
/// 2. 靜態檔根目錄指向暫存的假前端（含 index.html），不依賴實際的前端建置，
/// 3. 連原站的 HttpClient 換成讀樣本檔的 <see cref="FakeOriginHandler"/>，
/// 4. 抓取的請求間隔與重試等待設為 0（測試不等真實時間），可用 <see cref="Settings"/> 覆寫其他設定。
/// </summary>
public sealed class TestApiFactory : WebApplicationFactory<Program>
{
    private readonly string _root;
    private readonly bool _ownsRoot;

    public string DatabasePath => Path.Combine(DataRoot, "database", "englishnews.db");
    public string MediaPath => Path.Combine(DataRoot, "media");
    public string WebRootPath => Path.Combine(_root, "wwwroot");

    public const string IndexHtml = "<!doctype html><html><body><div id=\"app\">frontend-index</div></body></html>";

    /// <summary>假原站；預設讀 <c>Samples/origin</c>，可在建立時換成讀其他樣本資料夾的假原站。</summary>
    public FakeOriginHandler Origin { get; init; } = new();

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>額外的設定（鍵為設定路徑，例如 <c>EnglishNews:Fetch:RequestInterval</c>），須在主機啟動前設定。</summary>
    public Dictionary<string, string> Settings { get; } = new()
    {
        ["EnglishNews:Fetch:RequestInterval"] = "00:00:00",
        ["EnglishNews:Fetch:RetryBaseDelay"] = "00:00:00",
        // 登入速率限制：整合測試會在同一個 IP 上登入很多次，預設調高；速率限制本身的測試再自己設低
        ["EnglishNews:LoginRateLimit:PermitLimit"] = "100000",
    };

    /// <summary>資料（資料庫、媒體）所在的暫存目錄。</summary>
    public string DataRoot => _root;

    /// <param name="dataRoot">
    /// 指定資料目錄，用來模擬「站台重新啟動」：新的主機沿用同一份資料庫。指定時目錄由呼叫端清理，主機關閉時不刪除；
    /// 不指定則每個測試各自一個暫存目錄，主機關閉時刪除。
    /// </param>
    public static TestApiFactory OnExistingData(string dataRoot) => new(dataRoot, ownsRoot: false);

    /// <summary>同 <see cref="OnExistingData(string)"/>，並指定假原站（例如讀虛構樣本的假原站）。</summary>
    public static TestApiFactory OnExistingData(string dataRoot, FakeOriginHandler origin) => new(dataRoot, ownsRoot: false) { Origin = origin };

    public TestApiFactory() : this(Path.Combine(Path.GetTempPath(), "englishnews-tests", Guid.NewGuid().ToString("N")), ownsRoot: true)
    {
    }

    private TestApiFactory(string dataRoot, bool ownsRoot)
    {
        _ownsRoot = ownsRoot;
        _root = dataRoot;
        Directory.CreateDirectory(WebRootPath);
        File.WriteAllText(Path.Combine(WebRootPath, "index.html"), IndexHtml);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("EnglishNews:DataRoot", DataRoot);
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);

        builder.ConfigureServices((context, services) =>
        {
            services.AddSingleton(Time);
            Origin.Time = Time;
            // 靜態檔根目錄換成暫存的假前端（WebApplicationBuilder 建立後 UseWebRoot 不再生效，所以直接改環境物件）
            context.HostingEnvironment.WebRootPath = WebRootPath;
            context.HostingEnvironment.WebRootFileProvider = new PhysicalFileProvider(WebRootPath);

            // TestServer 沒有真正的連線，RemoteIpAddress 是空的：預設當成本機（127.0.0.1），
            // 測試可用 X-Test-Remote-Ip 標頭指定來源 IP，模擬從不同位址（或不受信任的代理）連進來
            services.AddTransient<IStartupFilter, TestRemoteIpStartupFilter>();

            services.AddHttpClient(OriginHttpClient.Name)
                .ConfigurePrimaryHttpMessageHandler(() => Origin);
        });
    }

    public const string RemoteIpHeader = "X-Test-Remote-Ip";

    private sealed class TestRemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = context.Request.Headers.TryGetValue(RemoteIpHeader, out var value)
                    ? IPAddress.Parse(value.ToString())
                    : IPAddress.Loopback;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;

        // SQLite 連線池會握著檔案，先釋放才刪得掉暫存目錄
        SqliteConnection.ClearAllPools();
        if (!_ownsRoot) return;
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* 暫存目錄清不掉不影響測試結果 */ }
        catch (UnauthorizedAccessException) { }
    }
}
