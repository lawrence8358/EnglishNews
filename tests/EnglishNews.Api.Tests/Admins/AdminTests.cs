using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Core.Admins;
using EnglishNews.Web;
using EnglishNews.Web.Api;
using Microsoft.Extensions.DependencyInjection;
using static EnglishNews.Api.Tests.Infrastructure.AdminApi;
using static EnglishNews.Api.Tests.Members.MemberTestHost;

namespace EnglishNews.Api.Tests.Admins;

/// <summary>
/// 系統管理員（#30）：首次設定、登入（輸錯延遲、雜湊儲存）、重設家人 PIN、管理功能只給管理員（403／401）、改密碼、忘記密碼的重設指令。
/// 管理員全站只有一位，所以每個測試用自己的站台（空的資料庫）。
/// </summary>
public sealed class AdminTests : IDisposable
{
    private readonly MemberTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private HttpClient NewBrowser() => _host.NewBrowser();

    private static async Task<AdminStatusResponse> StatusAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<AdminStatusResponse>("/api/admin/status", Ct))!;

    private async Task<HttpClient> AdminBrowserAsync() => await _host.Factory.CreateAdminClientAsync();

    // ---- 首次設定 ----

    [Fact]
    public async Task 沒有管理員時狀態要求首次設定_建立後自動登入_再次呼叫被拒絕()
    {
        var browser = NewBrowser();
        var before = await StatusAsync(browser);
        Assert.True(before.SetupRequired);
        Assert.False(before.SignedIn);

        var created = await SetupAsync(browser);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var after = await StatusAsync(browser);
        Assert.False(after.SetupRequired);
        Assert.True(after.SignedIn); // 建好後這個瀏覽器直接是管理員
        Assert.Equal(Username, after.Username);

        // 設定頁建好之後就不能再用：不管是誰、帶什麼帳密
        var again = await SetupAsync(NewBrowser(), "intruder", "another-pass-1");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var error = await again.Content.ReadFromJsonAsync<ApiError>(Ct);
        Assert.Equal("admin-exists", error!.Code);

        // 原本的管理員不受影響
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewBrowser())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewBrowser(), "intruder", "another-pass-1")).StatusCode);
    }

    [Theory]
    [InlineData(null, "long-enough-pw", "invalid-username")]
    [InlineData("", "long-enough-pw", "invalid-username")]
    [InlineData("has space", "long-enough-pw", "invalid-username")]
    [InlineData("這是中文帳號", "long-enough-pw", "invalid-username")]
    [InlineData("owner", null, "invalid-password")]
    [InlineData("owner", "short", "invalid-password")]
    [InlineData("owner", "        ", "invalid-password")]
    public async Task 首次設定的帳號與密碼要符合規則(string? username, string? password, string code)
    {
        var browser = NewBrowser();

        var response = await SetupAsync(browser, username!, password!);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
        Assert.True((await StatusAsync(browser)).SetupRequired); // 沒建成，仍可再設定
    }

    [Fact]
    public async Task 兩個瀏覽器同時首次設定_只有一個成功()
    {
        var results = await Task.WhenAll(
            SetupAsync(NewBrowser(), "first", "first-password-1"),
            SetupAsync(NewBrowser(), "second", "second-password-2"));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, _host.Query("SELECT COUNT(*) FROM Admins", r => r.GetInt32(0))[0]);
    }

    // ---- 登入 ----

    [Fact]
    public async Task 密碼以雜湊儲存_資料庫裡沒有明碼()
    {
        await SetupAsync(NewBrowser());

        var hash = _host.Query("SELECT PasswordHash FROM Admins", r => r.GetString(0)).Single();

        Assert.DoesNotContain(Password, hash);
        Assert.NotEqual(Password, hash);
        Assert.StartsWith("AQAAAA", hash); // ASP.NET Core Identity PasswordHasher v3 格式（PBKDF2、加鹽）
    }

    [Fact]
    public async Task 帳號或密碼錯誤無法登入_帳號不分大小寫_登出後失效()
    {
        await SetupAsync(NewBrowser());
        var browser = NewBrowser();

        var wrongPassword = await LoginAsync(browser, Username, "wrong-password");
        var wrongUser = await LoginAsync(browser, "nobody", Password);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongUser.StatusCode);
        Assert.Equal("credentials-incorrect", (await wrongPassword.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
        Assert.False((await StatusAsync(browser)).SignedIn);

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(browser, Username.ToUpperInvariant(), Password)).StatusCode);
        Assert.True((await StatusAsync(browser)).SignedIn);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/sync/status", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/admin/session", Ct)).StatusCode);
        Assert.False((await StatusAsync(browser)).SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/sync/status", Ct)).StatusCode);
    }

    [Fact]
    public async Task 連續輸錯超過三次後逐次加倍延遲_輸入正確即歸零()
    {
        await SetupAsync(NewBrowser());
        var browser = NewBrowser();
        _host.Delay.Clear();

        for (var i = 0; i < 3; i++) await LoginAsync(browser, Username, "wrong-password");
        Assert.Empty(_host.Delay.Delays); // 前三次不延遲

        for (var i = 0; i < 4; i++) await LoginAsync(browser, "nobody", "wrong-password"); // 帳號打錯也算
        Assert.Equal(
            [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)],
            _host.Delay.Delays);

        // 輸入正確仍要先等延遲（不能繞過），成功後歸零
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(browser)).StatusCode);
        Assert.Equal(5, _host.Delay.Delays.Count);
        _host.Delay.Clear();
        await LoginAsync(browser, Username, "wrong-password");
        Assert.Empty(_host.Delay.Delays);
    }

    [Fact]
    public async Task 管理員身分和家人身分分開_互相不能代替()
    {
        var admin = await AdminBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/me", Ct)).StatusCode); // 管理員不是家庭成員

        var (member, _) = await _host.SignedInAsync();
        Assert.False((await StatusAsync(member)).SignedIn); // 家人也不是管理員
    }

    // ---- 管理功能只給管理員 ----

    [Fact]
    public async Task 未登入呼叫管理_API_回_401()
    {
        await SetupAsync(NewBrowser());
        var anonymous = NewBrowser();
        var target = await CreateMemberAsync(anonymous);

        foreach (var (method, url) in ManagementRequests(target.Id))
        {
            var response = await anonymous.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(new { pin = "4321" }) }, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {url} 應回 401，實際 {(int)response.StatusCode}");
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync("/api/sync/schedule", new { kind = "Daily", time = "07:00" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/sync/backfill", new { month = "2026-11" }, Ct)).StatusCode);
    }

    [Fact]
    public async Task 一般成員呼叫管理_API_回_403()
    {
        await SetupAsync(NewBrowser());
        var (browser, member) = await _host.SignedInAsync();
        var other = await CreateMemberAsync(browser);

        foreach (var (method, url) in ManagementRequests(other.Id))
        {
            var response = await browser.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(new { pin = "4321" }) }, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {url} 應回 403，實際 {(int)response.StatusCode}");
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PutAsJsonAsync("/api/sync/schedule", new { kind = "Daily", time = "07:00" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/sync/backfill", new { month = "2026-11" }, Ct)).StatusCode);

        // 什麼都沒被改到：成員還在、同步沒有被觸發
        var admin = await AdminBrowserAsync();
        Assert.Contains((await admin.GetFromJsonAsync<List<AdminMemberDto>>("/api/admin/members", Ct))!, m => m.Id == other.Id);
        Assert.Empty((await admin.GetFromJsonAsync<List<SyncRunResponse>>("/api/sync/runs", Ct))!);
        Assert.Equal(member.Id, (await browser.GetFromJsonAsync<MemberDto>("/api/me", Ct))!.Id); // 自己的家人身分照常可用
    }

    /// <summary>會被擋下的管理請求：重設 PIN、刪除成員、成員清單、手動同步、同步紀錄、排程設定、改密碼。</summary>
    private static IEnumerable<(HttpMethod, string)> ManagementRequests(int memberId) =>
    [
        (HttpMethod.Post, $"/api/admin/members/{memberId}/pin"),
        (HttpMethod.Delete, $"/api/admin/members/{memberId}"),
        (HttpMethod.Get, "/api/admin/members"),
        (HttpMethod.Post, "/api/admin/password"),
        (HttpMethod.Post, "/api/sync"),
        (HttpMethod.Get, "/api/sync/runs"),
        (HttpMethod.Get, "/api/sync/status"),
        (HttpMethod.Get, "/api/sync/schedule"),
    ];

    // ---- 重設 PIN、刪除成員 ----

    [Fact]
    public async Task 管理員重設成員_PIN_成員只能用新_PIN_進入_舊的學習資料保留()
    {
        var (memberBrowser, member) = await _host.SignedInAsync(pin: "1234");
        await memberBrowser.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("dark"), Ct);

        var admin = await AdminBrowserAsync();
        var listed = (await admin.GetFromJsonAsync<List<AdminMemberDto>>("/api/admin/members", Ct))!;
        Assert.Contains(listed, m => m.Id == member.Id && m.Name == member.Name);

        var reset = await admin.PostAsJsonAsync($"/api/admin/members/{member.Id}/pin", new ResetPinRequest("9876"), Ct);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        // 舊 PIN 進不去，新 PIN 進得去
        var fresh = NewBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(fresh, member.Id, "1234")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(fresh, member.Id, "9876")).StatusCode);

        // 學習資料都還在
        var setting = await fresh.GetFromJsonAsync<SettingDto>("/api/me/settings/theme", Ct);
        Assert.Equal("dark", setting!.Value);

        // 原本裝置上的舊登入失效（PIN 可能就是外流才要換）
        Assert.Equal(HttpStatusCode.Unauthorized, (await memberBrowser.GetAsync("/api/me", Ct)).StatusCode);

        // PIN 也是雜湊存的
        var hash = _host.Query($"SELECT PinHash FROM Members WHERE Id = {member.Id}", r => r.GetString(0)).Single();
        Assert.DoesNotContain("9876", hash);
    }

    [Fact]
    public async Task 重設_PIN_會清掉輸錯造成的延遲()
    {
        var (_, member) = await _host.SignedInAsync(pin: "1234");
        var stranger = NewBrowser();
        for (var i = 0; i < 5; i++) await SignInAsync(stranger, member.Id, "0000");
        _host.Delay.Clear();

        var admin = await AdminBrowserAsync();
        await admin.PostAsJsonAsync($"/api/admin/members/{member.Id}/pin", new ResetPinRequest("2468"), Ct);

        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(NewBrowser(), member.Id, "2468")).StatusCode);
        Assert.Empty(_host.Delay.Delays);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("abcd")]
    public async Task 重設_PIN_必須是_4_位數字(string? pin)
    {
        var admin = await AdminBrowserAsync();
        var member = await CreateMemberAsync(admin);

        var response = await admin.PostAsJsonAsync($"/api/admin/members/{member.Id}/pin", new ResetPinRequest(pin), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(NewBrowser(), member.Id, "1234")).StatusCode); // 原本的 PIN 沒變
    }

    [Fact]
    public async Task 重設或刪除不存在的成員回_404()
    {
        var admin = await AdminBrowserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/admin/members/9999/pin", new ResetPinRequest("1234"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync("/api/admin/members/9999", Ct)).StatusCode);
    }

    [Fact]
    public async Task 管理員可以刪除成員_連同個人資料()
    {
        var (memberBrowser, member) = await _host.SignedInAsync();
        await memberBrowser.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("dark"), Ct);
        var admin = await AdminBrowserAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/members/{member.Id}", Ct)).StatusCode);

        Assert.DoesNotContain((await admin.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct))!, m => m.Id == member.Id);
        Assert.Equal(0, _host.Query($"SELECT COUNT(*) FROM MemberSettings WHERE MemberId = {member.Id}", r => r.GetInt32(0))[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await memberBrowser.GetAsync("/api/me", Ct)).StatusCode);
    }

    // ---- 管理員自己的密碼 ----

    [Fact]
    public async Task 管理員改密碼_要輸入目前的密碼_改好後舊密碼失效且其他裝置被登出()
    {
        var phone = await AdminBrowserAsync();
        var laptop = NewBrowser();
        await LoginAsync(laptop);

        var wrong = await phone.PostAsJsonAsync("/api/admin/password", new ChangeAdminPasswordRequest("not-my-password", "brand-new-pass-1"), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        var tooShort = await phone.PostAsJsonAsync("/api/admin/password", new ChangeAdminPasswordRequest(Password, "short"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);

        var changed = await phone.PostAsJsonAsync("/api/admin/password", new ChangeAdminPasswordRequest(Password, "brand-new-pass-1"), Ct);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        Assert.True((await StatusAsync(phone)).SignedIn); // 目前這台重新簽發，不用再登入
        Assert.False((await StatusAsync(laptop)).SignedIn); // 其他裝置的舊登入失效
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewBrowser(), Username, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewBrowser(), Username, "brand-new-pass-1")).StatusCode);
    }

    // ---- 忘記管理員密碼：重設指令 ----

    [Fact]
    public async Task 重設指令_沒有管理員時提示直接首次設定()
    {
        var (code, output, error) = await RunResetAsync("new-password-1");

        Assert.Equal(1, code);
        Assert.Contains("首次設定", error);
        Assert.Empty(output);
    }

    [Fact]
    public async Task 重設指令_重設密碼後舊密碼與舊登入失效()
    {
        var admin = await AdminBrowserAsync();

        var (code, output, _) = await RunResetAsync("recovered-pass-9");

        Assert.Equal(0, code);
        Assert.Contains(Username, output); // 順便告訴主人帳號是什麼
        Assert.False((await StatusAsync(admin)).SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewBrowser(), Username, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewBrowser(), Username, "recovered-pass-9")).StatusCode);
    }

    [Fact]
    public async Task 重設指令_沒有帶密碼時從標準輸入讀_太短不修改()
    {
        await SetupAsync(NewBrowser());

        var (shortCode, _, shortError) = await RunResetAsync(null, input: "short\n");
        Assert.Equal(2, shortCode);
        Assert.Contains("至少要", shortError);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewBrowser())).StatusCode); // 密碼沒變

        var (code, _, _) = await RunResetAsync(null, input: "typed-in-password\n");
        Assert.Equal(0, code);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewBrowser(), Username, "typed-in-password")).StatusCode);
    }

    private async Task<(int Code, string Output, string Error)> RunResetAsync(string? password, string input = "")
    {
        _ = _host.Factory.Server; // 確保資料庫已建立
        var output = new StringWriter();
        var error = new StringWriter();
        var code = await AdminCommands.ResetAdminPasswordAsync(
            _host.Factory.Services, password is null ? [] : [password], new StringReader(input), output, error);
        return (code, output.ToString(), error.ToString());
    }
}
