using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests.Security;

/// <summary>
/// 路由權限白名單（#49）：站台要公開部署，沒登入就不能看到任何課程內容。
/// 這裡把「所有端點」逐一列出各自需要的身分；新增端點沒有列在這裡、或沒有明確標授權（<c>AllowAnonymous</c> 或授權政策），測試就會失敗，
/// 逼著新增端點的人決定它要不要登入。新增端點請在 <see cref="Expected"/> 補一行。
/// </summary>
public sealed class RouteAuthorizationTests : IDisposable
{
    /// <summary>端點需要的身分。</summary>
    private enum Access
    {
        /// <summary>匿名可用：只有登入、首次設定、成員選擇、健康檢查、robots.txt 與前端頁面。</summary>
        Anonymous,

        /// <summary>成員或管理員（課程清單、課程內容、單字、練習題、句子、媒體檔）。</summary>
        MemberOrAdmin,

        /// <summary>通過 PIN 驗證的成員（個人資料）。</summary>
        Member,

        /// <summary>管理員。</summary>
        Admin,
        Aligner,
    }

    private static readonly Dictionary<string, Access> Expected = new()
    {
        ["GET /api/aligner/pending"] = Access.Aligner,
        ["GET /api/aligner/audio/{audioId:int}"] = Access.Aligner,
        ["PUT /api/aligner/timings"] = Access.Aligner,
        ["GET /api/admin/aligner/status"] = Access.Admin,
        ["POST /api/admin/aligner/tokens"] = Access.Admin,
        ["DELETE /api/admin/aligner/tokens/{id:int}"] = Access.Admin,
        ["POST /api/admin/aligner/tokens/{id:int}/regenerate"] = Access.Admin,
        ["PUT /api/me/avatar"] = Access.Member,
        ["PUT /api/admin/members/{id:int}/avatar"] = Access.Admin,
        // —— 匿名：進站需要的最少端點 ——
        ["GET /api/health"] = Access.Anonymous,
        ["GET /api/members"] = Access.Anonymous,
        ["POST /api/session"] = Access.Anonymous,
        ["DELETE /api/session"] = Access.Anonymous,
        ["GET /api/admin/status"] = Access.Anonymous,
        ["POST /api/admin/setup"] = Access.Anonymous,
        ["POST /api/admin/session"] = Access.Anonymous,
        ["DELETE /api/admin/session"] = Access.Anonymous,
        ["GET /robots.txt"] = Access.Anonymous,
        ["* /api/{*path:nonfile}"] = Access.Anonymous, // 不存在的 /api 路徑回 404
        ["GET {*path:nonfile}"] = Access.Anonymous, // 前端頁面（SPA fallback）：只是殼，不含課程內容
        ["HEAD {*path:nonfile}"] = Access.Anonymous,

        // —— 成員或管理員：課程內容與媒體 ——
        ["GET /api/lessons"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}/vocabulary"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}/levels/{level:int}"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}/levels/{level:int}/note-sheet"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}/audio"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}/sentences"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}/audio/{kind}"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}/image"] = Access.MemberOrAdmin,
        ["GET /api/lessons/{id:int}/exercises"] = Access.MemberOrAdmin,
        ["GET /api/exercises/{exerciseId:int}/audio"] = Access.MemberOrAdmin,
        ["GET /api/exercises/{exerciseId:int}/questions/{position:int}/audio"] = Access.MemberOrAdmin,
        ["GET /api/exercises/{exerciseId:int}/questions/{position:int}/hint"] = Access.MemberOrAdmin,

        // —— 成員：個人資料 ——
        ["GET /api/me"] = Access.Member,
        ["PUT /api/me"] = Access.Member,
        ["POST /api/me/pin"] = Access.Member,
        ["DELETE /api/me"] = Access.Member,
        ["GET /api/me/settings"] = Access.Member,
        ["GET /api/me/settings/{key}"] = Access.Member,
        ["PUT /api/me/settings/{key}"] = Access.Member,
        ["GET /api/me/lessons"] = Access.Member,
        ["GET /api/me/lessons/dashboard"] = Access.Member,
        ["PUT /api/me/lessons/{id:int}/reading-position"] = Access.Member,
        ["PUT /api/me/lessons/{id:int}/favorite"] = Access.Member,
        ["DELETE /api/me/lessons/{id:int}/favorite"] = Access.Member,
        ["GET /api/me/flashcards"] = Access.Member,
        ["POST /api/me/lessons/{id:int}/flashcards"] = Access.Member,
        ["GET /api/me/lessons/{id:int}/exercises"] = Access.Member,
        ["POST /api/me/exercises/{exerciseId:int}/attempts"] = Access.Member,
        ["GET /api/me/mistakes"] = Access.Member,
        ["GET /api/me/mistakes/settings"] = Access.Member,
        ["PUT /api/me/mistakes/settings"] = Access.Member,
        ["GET /api/me/mistakes/{questionId:int}/practice"] = Access.Member,
        ["POST /api/me/mistakes/{questionId:int}/practice"] = Access.Member,
        ["POST /api/me/mistakes/reviews"] = Access.Member,
        ["GET /api/me/flashcards/review"] = Access.Member,
        ["POST /api/me/flashcards/{id:int}/review"] = Access.Member,
        ["GET /api/me/lessons/{id:int}/writing"] = Access.Member,
        ["PUT /api/me/lessons/{id:int}/writing"] = Access.Member,
        ["GET /api/me/stats"] = Access.Member,
        ["GET /api/me/writing"] = Access.Member,

        // —— 管理員 ——
        ["POST /api/members"] = Access.Admin,
        ["POST /api/lessons/{id:int}/reparse"] = Access.Admin,
        ["POST /api/admin/password"] = Access.Admin,
        ["GET /api/admin/members"] = Access.Admin,
        ["POST /api/admin/members/{id:int}/pin"] = Access.Admin,
        ["DELETE /api/admin/members/{id:int}"] = Access.Admin,
        ["POST /api/sync"] = Access.Admin,
        ["POST /api/sync/backfill"] = Access.Admin,
        ["GET /api/sync/runs"] = Access.Admin,
        ["GET /api/sync/runs/{id:int}"] = Access.Admin,
        ["GET /api/sync/status"] = Access.Admin,
        ["GET /api/sync/schedule"] = Access.Admin,
        ["PUT /api/sync/schedule"] = Access.Admin,
    };

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
            Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
        ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };
    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>站台上實際的端點，與各自「明確標示」的授權；沒有明確標示的回傳 null。</summary>
    private List<(string Key, string Method, string Pattern, Access? Declared)> ActualEndpoints()
    {
        _ = _factory.Server; // 確保主機已啟動
        var result = new List<(string, string, string, Access?)>();
        foreach (var endpoint in _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = endpoint.RoutePattern.RawText ?? "";
            if (pattern.Length > 1) pattern = pattern.TrimEnd('/'); // 群組的空路徑端點會是 /api/me/，視為 /api/me
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
            foreach (var method in methods is { Count: > 0 } ? methods : ["*"])
            {
                result.Add(($"{method} {pattern}", method, pattern, Declared(endpoint)));
            }
        }
        return result;
    }

    private static Access? Declared(RouteEndpoint endpoint)
    {
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null) return Access.Anonymous;

        var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).ToList();
        if (policies.Count == 0) return null;
        if (policies.Contains(AlignerAuth.Policy)) return Access.Aligner;
        if (policies.Contains(AdminAuth.Policy)) return Access.Admin;
        if (policies.Contains(AccessPolicies.Member)) return Access.Member;
        return policies.Contains(AccessPolicies.Content) ? Access.MemberOrAdmin : null;
    }

    [Fact]
    public void 每個端點都明確標了授權_而且和白名單一致()
    {
        var actual = ActualEndpoints();
        Assert.NotEmpty(actual);

        var unmarked = actual.Where(e => e.Declared is null).Select(e => e.Key).ToList();
        Assert.True(unmarked.Count == 0, "這些端點沒有標授權（請標 AllowAnonymous 或授權政策）：" + string.Join("、", unmarked));

        var unlisted = actual.Where(e => !Expected.ContainsKey(e.Key)).Select(e => e.Key).ToList();
        Assert.True(unlisted.Count == 0, "這些端點沒有列入 RouteAuthorizationTests.Expected 白名單（請決定它需要什麼身分）：" + string.Join("、", unlisted));

        var stale = Expected.Keys.Except(actual.Select(e => e.Key)).ToList();
        Assert.True(stale.Count == 0, "白名單列了不存在的端點：" + string.Join("、", stale));

        var wrong = actual.Where(e => Expected[e.Key] != e.Declared).Select(e => $"{e.Key}（標的是 {e.Declared}，白名單是 {Expected[e.Key]}）").ToList();
        Assert.True(wrong.Count == 0, "端點的授權與白名單不一致：" + string.Join("、", wrong));
    }

    [Fact]
    public async Task 未登入呼叫每個要求身分的端點一律_401()
    {
        using var anonymous = _factory.CreateClient();

        foreach (var endpoint in ActualEndpoints().Where(e => Expected[e.Key] != Access.Anonymous))
        {
            using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), SampleUrl(endpoint.Pattern));
            if (endpoint.Method is "POST" or "PUT" or "DELETE") request.Content = JsonContent.Create(new { });
            var response = await anonymous.SendAsync(request, Ct);

            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{endpoint.Key} 未登入應回 401，實際 {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task 匿名端點不要求身分()
    {
        using var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/health", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/members", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/admin/status", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/robots.txt", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/lessons/1", Ct)).StatusCode); // 前端頁面的殼
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/not-a-route", Ct)).StatusCode);
    }

    [Fact]
    public async Task 成員與管理員都能讀課程內容與媒體_沒登入不行()
    {
        using var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
        var lessons = await LessonsAsync(admin);
        var id = lessons[0].Id;
        using var member = await _factory.CreateMemberClientAsync();
        using var anonymous = _factory.CreateClient();

        foreach (var url in new[] { "/api/lessons", $"/api/lessons/{id}", $"/api/lessons/{id}/vocabulary", $"/api/lessons/{id}/exercises", $"/api/lessons/{id}/audio", $"/api/lessons/{id}/sentences", $"/api/lessons/{id}/image" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, Ct)).StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, (await member.GetAsync(url, Ct)).StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, (await admin.GetAsync(url, Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task 新增成員要管理員身分_不能自己註冊後看內容()
    {
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/members", new CreateMemberRequest("路人", "1234"), Ct)).StatusCode);

        using var member = await _factory.CreateMemberClientAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/members", new CreateMemberRequest("路人", "1234"), Ct)).StatusCode);
    }

    [Fact]
    public async Task 管理員身分不能當成成員存取個人資料端點()
    {
        using var admin = await _factory.CreateAdminClientAsync();
        var member = await MemberTestHost.CreateMemberAsync(admin); // 管理員 id 與成員 id 都是 1：不能因此被當成這位成員

        foreach (var url in new[] { "/api/me", "/api/me/lessons", "/api/me/flashcards", "/api/me/mistakes", "/api/me/settings" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync(url, Ct)).StatusCode);
        }
        Assert.Equal(1, member.Id);
    }

    /// <summary>把路由樣板換成可以呼叫的網址（路由參數一律填 1 或字串）。</summary>
    private static string SampleUrl(string pattern) =>
        Regex.Replace(pattern, @"\{\*{0,2}(\w+)(:[^}]*)?\}", m => m.Groups[2].Value.Contains("int") ? "1" : "x");
}
