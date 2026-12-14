using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Core.Members;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EnglishNews.Api.Tests.Members;

/// <summary>PIN 輸錯後的延遲只記錄、不真的等待，測試才不會變慢。</summary>
public sealed class RecordingPinDelay : IPinDelay
{
    private readonly List<TimeSpan> _delays = [];

    public IReadOnlyList<TimeSpan> Delays
    {
        get { lock (_delays) { return [.. _delays]; } }
    }

    public void Clear()
    {
        lock (_delays) { _delays.Clear(); }
    }

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        lock (_delays) { _delays.Add(delay); }
        return Task.CompletedTask;
    }
}

/// <summary>
/// 成員測試共用的站台與小工具。每個測試用自己的客戶端（各自的 cookie），
/// 成員名稱用隨機字尾避免同一個站台內的測試互相衝突。
/// </summary>
public sealed class MemberTestHost : IDisposable
{
    public TestApiFactory Base { get; } = new();
    public RecordingPinDelay Delay { get; } = new();
    public WebApplicationFactory<Program> Factory { get; }

    public MemberTestHost()
    {
        Factory = Base.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IPinDelay>(Delay))));
    }

    /// <summary>新的瀏覽器：有自己的 cookie 罐，不自動跟隨轉址。</summary>
    public HttpClient NewBrowser(WebApplicationFactory<Program>? factory = null) =>
        (factory ?? Factory).CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });

    public static string UniqueName(string prefix = "成員") => $"{prefix}{Guid.NewGuid():N}"[..12];

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// 新增成員要管理員身分：借用這個瀏覽器的 cookie 罐短暫以管理員登入（還沒有管理員就先首次設定），
    /// 新增完立刻登出管理員，所以呼叫後這個瀏覽器的身分不變。
    /// </summary>
    public static async Task<HttpResponseMessage> AddMemberRawAsync(HttpClient client, string? name, string? pin)
    {
        var status = await client.GetFromJsonAsync<AdminStatusResponse>("/api/admin/status", Ct);
        if (status!.SignedIn) return await client.PostAsJsonAsync("/api/members", new CreateMemberRequest(name, pin), Ct); // 本來就是管理員

        var setup = await AdminApi.SetupAsync(client);
        if (setup.StatusCode == HttpStatusCode.Conflict)
        {
            Assert.Equal(HttpStatusCode.OK, (await AdminApi.LoginAsync(client)).StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, setup.StatusCode);
        }
        try
        {
            return await client.PostAsJsonAsync("/api/members", new CreateMemberRequest(name, pin), Ct);
        }
        finally
        {
            await client.DeleteAsync("/api/admin/session", Ct);
        }
    }

    public static async Task<MemberDto> CreateMemberAsync(HttpClient client, string? name = null, string pin = "1234")
    {
        var response = await AddMemberRawAsync(client, name ?? UniqueName(), pin);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MemberDto>(Ct))!;
    }

    public static Task<HttpResponseMessage> SignInAsync(HttpClient client, int memberId, string pin) =>
        client.PostAsJsonAsync("/api/session", new SignInRequest(memberId, pin), Ct);

    /// <summary>新增一位成員並以該成員身分進入，回傳已帶著登入 cookie 的瀏覽器。</summary>
    public async Task<(HttpClient Browser, MemberDto Member)> SignedInAsync(string pin = "1234", string? name = null)
    {
        var browser = NewBrowser();
        var member = await CreateMemberAsync(browser, name, pin);
        var response = await SignInAsync(browser, member.Id, pin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (browser, member);
    }

    /// <summary>直接讀資料庫檔（唯讀），檢查實際存了什麼。</summary>
    public List<T> Query<T>(string sql, Func<SqliteDataReader, T> read)
    {
        _ = Factory.Server; // 確保主機已啟動、資料庫已建立
        using var connection = new SqliteConnection($"Data Source={Base.DatabasePath};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(read(reader));
        return rows;
    }

    public void Dispose()
    {
        Factory.Dispose();
        Base.Dispose();
    }
}
