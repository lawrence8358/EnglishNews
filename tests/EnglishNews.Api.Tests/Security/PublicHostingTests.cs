using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;

namespace EnglishNews.Api.Tests.Security;

/// <summary>公開部署（#49）：noindex、反向代理（X-Forwarded-*）下的 Secure cookie、登入端點的 IP 速率限制。</summary>
public sealed class PublicHostingTests : IDisposable
{
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var disposable in _disposables) disposable.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private TestApiFactory NewFactory(Dictionary<string, string>? settings = null)
    {
        var factory = new TestApiFactory();
        foreach (var (key, value) in settings ?? []) factory.Settings[key] = value;
        _disposables.Add(factory);
        return factory;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string? remoteIp = null, string? forwardedProto = null, string? forwardedFor = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (remoteIp is not null) request.Headers.Add(TestApiFactory.RemoteIpHeader, remoteIp);
        if (forwardedProto is not null) request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        return request;
    }

    private static string SetCookieOf(HttpResponseMessage response, string cookieName) =>
        response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(cookieName + "=", StringComparison.Ordinal));

    // —— noindex ——

    [Theory]
    [InlineData("/")]
    [InlineData("/lessons/1")]
    [InlineData("/index.html")]
    [InlineData("/assets/missing.js")]
    [InlineData("/robots.txt")]
    [InlineData("/api/health")]
    [InlineData("/api/lessons")]
    [InlineData("/api/not-a-route")]
    public async Task 每個回應都帶_noindex_標頭(string url)
    {
        using var client = NewFactory().CreateClient();

        var response = await client.GetAsync(url, Ct);

        Assert.Equal("noindex, nofollow", Assert.Single(response.Headers.GetValues("X-Robots-Tag")));
    }

    [Fact]
    public async Task 速率限制的_429_回應也帶_noindex()
    {
        using var client = NewFactory(new() { ["EnglishNews:LoginRateLimit:PermitLimit"] = "1" }).CreateClient();
        await client.PostAsJsonAsync("/api/admin/session", new AdminCredentialsRequest("a", "b"), Ct);

        var limited = await client.PostAsJsonAsync("/api/admin/session", new AdminCredentialsRequest("a", "b"), Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("noindex, nofollow", Assert.Single(limited.Headers.GetValues("X-Robots-Tag")));
    }

    [Fact]
    public async Task robots_txt_禁止所有爬蟲抓取任何路徑()
    {
        using var client = NewFactory().CreateClient();

        var response = await client.GetAsync("/robots.txt", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync(Ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["User-agent: *", "Disallow: /"], lines);
    }

    // —— 反向代理：X-Forwarded-Proto 與 Secure cookie ——

    [Fact]
    public async Task 代理轉述_https_時成員與管理員登入_cookie_帶_Secure_HttpOnly_SameSite_Lax()
    {
        var factory = NewFactory();
        using var admin = await factory.CreateAdminClientAsync(); // http：先建立管理員與成員
        var member = await MemberTestHost.CreateMemberAsync(admin);
        using var client = factory.CreateClient();

        var memberSignIn = Request(HttpMethod.Post, "/api/session", forwardedProto: "https");
        memberSignIn.Content = JsonContent.Create(new SignInRequest(member.Id, "1234"));
        var memberResponse = await client.SendAsync(memberSignIn, Ct);
        var adminSignIn = Request(HttpMethod.Post, "/api/admin/session", forwardedProto: "https");
        adminSignIn.Content = JsonContent.Create(new AdminCredentialsRequest(AdminApi.Username, AdminApi.Password));
        var adminResponse = await client.SendAsync(adminSignIn, Ct);

        Assert.Equal(HttpStatusCode.OK, memberResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
        foreach (var cookie in new[] { SetCookieOf(memberResponse, MemberAuth.CookieName), SetCookieOf(adminResponse, AdminAuth.CookieName) })
        {
            Assert.Contains("; secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("; httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("; samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task 沒有經過代理的_http_請求_cookie_不帶_Secure_內網照常能用()
    {
        var factory = NewFactory();
        using var admin = await factory.CreateAdminClientAsync();
        var member = await MemberTestHost.CreateMemberAsync(admin);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/session", new SignInRequest(member.Id, "1234"), Ct);

        Assert.DoesNotContain("; secure", SetCookieOf(response, MemberAuth.CookieName), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 不受信任的來源偽造_X_Forwarded_Proto_會被忽略()
    {
        var factory = NewFactory();
        using var admin = await factory.CreateAdminClientAsync();
        var member = await MemberTestHost.CreateMemberAsync(admin);
        using var client = factory.CreateClient();

        var request = Request(HttpMethod.Post, "/api/session", remoteIp: "203.0.113.9", forwardedProto: "https");
        request.Content = JsonContent.Create(new SignInRequest(member.Id, "1234"));
        var response = await client.SendAsync(request, Ct);

        Assert.DoesNotContain("; secure", SetCookieOf(response, MemberAuth.CookieName), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 設定為信任的代理網段_才採用它轉述的協定()
    {
        var factory = NewFactory(new() { ["EnglishNews:Proxy:KnownNetworks:0"] = "172.16.0.0/12" });
        using var admin = await factory.CreateAdminClientAsync();
        var member = await MemberTestHost.CreateMemberAsync(admin);
        using var client = factory.CreateClient();

        var request = Request(HttpMethod.Post, "/api/session", remoteIp: "172.18.0.2", forwardedProto: "https");
        request.Content = JsonContent.Create(new SignInRequest(member.Id, "1234"));
        var response = await client.SendAsync(request, Ct);

        Assert.Contains("; secure", SetCookieOf(response, MemberAuth.CookieName), StringComparison.OrdinalIgnoreCase);
    }

    // —— 登入速率限制 ——

    [Fact]
    public async Task 成員_PIN_登入超過速率限制回_429_並告知多久後可重試()
    {
        var factory = NewFactory(new() { ["EnglishNews:LoginRateLimit:PermitLimit"] = "3" });
        using var admin = await factory.CreateAdminClientAsync();
        var member = await MemberTestHost.CreateMemberAsync(admin);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestApiFactory.RemoteIpHeader, "198.51.100.20"); // 另一個 IP：建立管理員已經用掉本機 IP 的額度

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/session", new SignInRequest(member.Id, "0000"), Ct)).StatusCode);
        }
        var limited = await client.PostAsJsonAsync("/api/session", new SignInRequest(member.Id, "1234"), Ct); // 連正確的 PIN 也擋

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Equal("too-many-requests", (await limited.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
        Assert.False(limited.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task 管理員登入與首次設定也受速率限制_不同_IP_各自計算()
    {
        var factory = NewFactory(new() { ["EnglishNews:LoginRateLimit:PermitLimit"] = "2" });
        using var client = factory.CreateClient();
        var wrong = new AdminCredentialsRequest("nobody", "wrong-password");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/admin/session", wrong, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/admin/session", wrong, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/admin/session", wrong, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/admin/setup", wrong, Ct)).StatusCode);

        var other = Request(HttpMethod.Post, "/api/admin/session", remoteIp: "198.51.100.7");
        other.Content = JsonContent.Create(wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(other, Ct)).StatusCode);
    }

    [Fact]
    public async Task 代理轉述的用戶端_IP_各自計算_偽造的_X_Forwarded_For_繞不過限制()
    {
        var factory = NewFactory(new() { ["EnglishNews:LoginRateLimit:PermitLimit"] = "1" });
        using var client = factory.CreateClient();
        var wrong = JsonContent.Create(new AdminCredentialsRequest("nobody", "wrong-password"));

        // 本機的反向代理（受信任）轉述兩個不同的訪客：各有各的額度
        foreach (var visitor in new[] { "198.51.100.1", "198.51.100.2" })
        {
            var request = Request(HttpMethod.Post, "/api/admin/session", forwardedFor: visitor);
            request.Content = JsonContent.Create(new AdminCredentialsRequest("nobody", "wrong-password"));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request, Ct)).StatusCode);
        }
        var again = Request(HttpMethod.Post, "/api/admin/session", forwardedFor: "198.51.100.1");
        again.Content = wrong;
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(again, Ct)).StatusCode);

        // 不受信任的來源每次換一個 X-Forwarded-For，仍算同一個 IP（標頭被忽略）
        var attempts = new List<HttpStatusCode>();
        foreach (var spoofed in new[] { "10.9.9.1", "10.9.9.2", "10.9.9.3" })
        {
            var request = Request(HttpMethod.Post, "/api/admin/session", remoteIp: "203.0.113.50", forwardedFor: spoofed);
            request.Content = JsonContent.Create(new AdminCredentialsRequest("nobody", "wrong-password"));
            attempts.Add((await client.SendAsync(request, Ct)).StatusCode);
        }
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], attempts);
    }

    [Fact]
    public async Task 速率限制只管登入類端點_其他端點不受影響()
    {
        var factory = NewFactory(new() { ["EnglishNews:LoginRateLimit:PermitLimit"] = "1" });
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/members", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/status", Ct)).StatusCode);
        }
    }
}
