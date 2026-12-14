using System.Net;
using System.Net.Http.Json;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EnglishNews.Api.Tests.Infrastructure;

/// <summary>測試用的管理員小工具：建立管理員、登入，取得已帶著管理員登入 cookie 的瀏覽器。</summary>
public static class AdminApi
{
    public const string Username = "owner";
    public const string Password = "test-password";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>新的瀏覽器：有自己的 cookie 罐，不自動跟隨轉址。</summary>
    public static HttpClient NewBrowser(this WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });

    public static Task<HttpResponseMessage> SetupAsync(HttpClient client, string username = Username, string password = Password) =>
        client.PostAsJsonAsync("/api/admin/setup", new AdminCredentialsRequest(username, password), Ct);

    public static Task<HttpResponseMessage> LoginAsync(HttpClient client, string username = Username, string password = Password) =>
        client.PostAsJsonAsync("/api/admin/session", new AdminCredentialsRequest(username, password), Ct);

    /// <summary>
    /// 以管理員身分的瀏覽器：還沒有管理員就先首次設定（設定成功會自動登入），已經有（例如重新啟動後）就登入。
    /// </summary>
    public static async Task<HttpClient> CreateAdminClientAsync(this WebApplicationFactory<Program> factory)
    {
        var browser = factory.NewBrowser();
        var setup = await SetupAsync(browser);
        if (setup.StatusCode == HttpStatusCode.Conflict)
        {
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(browser)).StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, setup.StatusCode);
        }
        return browser;
    }

    /// <summary>
    /// 家人身分的瀏覽器：由管理員新增一位成員並以 PIN 進入。課程內容與媒體端點要求成員或管理員身分，
    /// 讀內容的測試用它，才不是匿名。
    /// </summary>
    public static async Task<HttpClient> CreateMemberClientAsync(this WebApplicationFactory<Program> factory)
    {
        var browser = factory.NewBrowser();
        var member = await Members.MemberTestHost.CreateMemberAsync(browser);
        Assert.Equal(HttpStatusCode.OK, (await Members.MemberTestHost.SignInAsync(browser, member.Id, "1234")).StatusCode);
        return browser;
    }
}
