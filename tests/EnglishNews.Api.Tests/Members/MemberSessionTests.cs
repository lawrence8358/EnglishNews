using System.Net;
using System.Net.Http.Json;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using static EnglishNews.Api.Tests.Members.MemberTestHost;

namespace EnglishNews.Api.Tests.Members;

/// <summary>以 PIN 進入、cookie 記住身分、切換成員、未驗證回 401、輸錯延遲。</summary>
public sealed class MemberSessionTests : IClassFixture<MemberTestHost>
{
    private readonly MemberTestHost _host;

    public MemberSessionTests(MemberTestHost host) => _host = host;

    [Fact]
    public async Task 正確_PIN_才能進入_之後_API_認得目前成員()
    {
        var client = _host.NewBrowser();
        var member = await CreateMemberAsync(client, pin: "2468");

        var response = await SignInAsync(client, member.Id, "2468");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(member, await response.Content.ReadFromJsonAsync<MemberDto>(Ct));
        Assert.Equal(member, await client.GetFromJsonAsync<MemberDto>("/api/me", Ct));
    }

    [Fact]
    public async Task 錯誤_PIN_回明確錯誤且不會進入()
    {
        var client = _host.NewBrowser();
        var member = await CreateMemberAsync(client, pin: "2468");

        var response = await SignInAsync(client, member.Id, "1357");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiError>(Ct);
        Assert.Equal("pin-incorrect", error!.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        Assert.False(response.Headers.Contains("Set-Cookie"), "失敗時不應發登入 cookie");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("abcd")]
    [InlineData(null)]
    public async Task 格式不對的_PIN_也一樣進不去(string? pin)
    {
        var client = _host.NewBrowser();
        var member = await CreateMemberAsync(client);

        var response = await SignInAsync(client, member.Id, pin!);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task 不存在的成員回_404()
    {
        var response = await SignInAsync(_host.NewBrowser(), 987654, "1234");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task 登入_cookie_是長效的_HttpOnly_重新整理與重啟後仍維持同一成員()
    {
        var client = _host.NewBrowser();
        var member = await CreateMemberAsync(client, pin: "1234");
        var response = await SignInAsync(client, member.Id, "1234");

        // 長效（有 expires，關掉瀏覽器還在）、HttpOnly、SameSite=Lax
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("1234", setCookie);

        // 重新整理頁面＝帶著同一個 cookie 再問一次
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(member, await client.GetFromJsonAsync<MemberDto>("/api/me", Ct));
        }

        // 站台重啟（新的主機行程、同一個資料資料夾）：簽章金鑰存在資料夾裡，cookie 仍然有效
        var cookie = setCookie.Split(';')[0];
        using var restarted = _host.Base.WithWebHostBuilder(_ => { });
        var afterRestart = restarted.CreateClient(new() { HandleCookies = false, AllowAutoRedirect = false });
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Cookie", cookie);
        var restartedResponse = await afterRestart.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, restartedResponse.StatusCode);
        Assert.Equal(member, await restartedResponse.Content.ReadFromJsonAsync<MemberDto>(Ct));
    }

    [Fact]
    public async Task 切換成員要輸入該成員的_PIN()
    {
        var (browser, alice) = await _host.SignedInAsync(pin: "1111");
        var bob = await CreateMemberAsync(browser, pin: "2222");

        // 拿 Alice 的 PIN 切不到 Bob，身分仍是 Alice
        var wrong = await SignInAsync(browser, bob.Id, "1111");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(alice, await browser.GetFromJsonAsync<MemberDto>("/api/me", Ct));

        // 輸入 Bob 自己的 PIN 才切過去
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(browser, bob.Id, "2222")).StatusCode);
        Assert.Equal(bob, await browser.GetFromJsonAsync<MemberDto>("/api/me", Ct));

        // 再切回 Alice
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(browser, alice.Id, "1111")).StatusCode);
        Assert.Equal(alice, await browser.GetFromJsonAsync<MemberDto>("/api/me", Ct));
    }

    [Fact]
    public async Task 登出後回到未驗證狀態()
    {
        var (browser, _) = await _host.SignedInAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/session", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/me", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/me")]
    [InlineData("PUT", "/api/me")]
    [InlineData("POST", "/api/me/pin")]
    [InlineData("DELETE", "/api/me")]
    [InlineData("GET", "/api/me/settings")]
    [InlineData("GET", "/api/me/settings/theme")]
    [InlineData("PUT", "/api/me/settings/theme")]
    public async Task 未通過_PIN_驗證時個人資料端點回_401(string method, string path)
    {
        var client = _host.NewBrowser();
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method != "GET") request.Content = JsonContent.Create(new { name = "x", pin = "1234", value = "x", oldPin = "1234", newPin = "5678" });

        var response = await client.SendAsync(request, Ct);

        // 是 401 本身，不是轉址到登入頁
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task 偽造或損壞的_cookie_也是_401()
    {
        var client = _host.NewBrowser();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Cookie", "en_member=CfDJ8not-a-real-cookie");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request, Ct)).StatusCode);
    }

    [Fact]
    public async Task 連續輸錯超過三次後逐次加倍延遲_輸入正確即歸零()
    {
        var client = _host.NewBrowser();
        var member = await CreateMemberAsync(client, pin: "1234");
        _host.Delay.Clear();

        // 前三次輸錯不延遲
        for (var i = 0; i < 3; i++) await SignInAsync(client, member.Id, "0000");
        Assert.Empty(_host.Delay.Delays);

        // 之後每次驗證前先延遲，逐次加倍、有上限（預設 0.5 秒起、最多 5 秒）
        for (var i = 0; i < 6; i++) await SignInAsync(client, member.Id, "0000");
        Assert.Equal(
            new[] { 500, 1000, 2000, 4000, 5000, 5000 }.Select(ms => TimeSpan.FromMilliseconds(ms)),
            _host.Delay.Delays);

        // 輸入正確仍會先延遲（不能靠先試對的那一次繞過），但成功後歸零
        _host.Delay.Clear();
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(client, member.Id, "1234")).StatusCode);
        Assert.Single(_host.Delay.Delays);

        _host.Delay.Clear();
        await SignInAsync(client, member.Id, "0000");
        Assert.Empty(_host.Delay.Delays);
    }

    [Fact]
    public async Task 延遲只算該成員自己的輸錯次數()
    {
        var client = _host.NewBrowser();
        var noisy = await CreateMemberAsync(client);
        var quiet = await CreateMemberAsync(client, pin: "1234");
        for (var i = 0; i < 5; i++) await SignInAsync(client, noisy.Id, "0000");
        _host.Delay.Clear();

        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(client, quiet.Id, "1234")).StatusCode);

        Assert.Empty(_host.Delay.Delays);
    }
}
