using System.Security.Claims;
using EnglishNews.Core;
using EnglishNews.Core.Data;
using EnglishNews.Core.Members;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnglishNews.Web.Api;

/// <summary>
/// 成員身分：PIN 驗證成功後發一個 cookie 記住目前成員。
/// 個人資料端點（<c>/api/me</c> 群組）要求這個身分，沒有或失效就回 401。
/// 排程管理與管理員端點要求另一種身分：管理員（見 <see cref="AdminAuth"/>）；系統狀態等端點不要求身分。
/// </summary>
public static class MemberAuth
{
    public const string Scheme = "member";
    public const string CookieName = "en_member";
    private const string StampClaim = "stamp";

    /// <summary>登入 cookie 的有效期限：家人的裝置通常是固定的，不必常常重新輸入 PIN。</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(60);

    public static IServiceCollection AddMemberAuth(this IServiceCollection services)
    {
        // cookie 的簽章金鑰存在資料資料夾（volume）裡，容器重啟或更新映像後既有的登入不會失效
        services.AddDataProtection().SetApplicationName("EnglishNews");
        services.AddOptions<KeyManagementOptions>()
            .Configure<IOptions<EnglishNewsOptions>>((keys, options) =>
            {
                var dir = options.Value.KeysPath;
                Directory.CreateDirectory(dir);
                keys.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(dir), NullLoggerFactory.Instance);
            });

        services.AddAuthentication(Scheme)
            .AddCookie(Scheme, options =>
            {
                options.Cookie.Name = CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                // 內網多半是 http：依請求決定是否加 Secure，走 https 時自動加上
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = Lifetime;
                options.SlidingExpiration = true;

                // API 沒有登入頁可以導向：一律回狀態碼，由前端導向成員選擇
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = ValidateAgainstDatabaseAsync;
            });
        services.AddAuthorization();
        return services;
    }

    /// <summary>cookie 簽發後成員被刪除、或 PIN 改過（安全戳記不同），這張 cookie 就不再有效。</summary>
    private static async Task ValidateAgainstDatabaseAsync(CookieValidatePrincipalContext context)
    {
        var id = IdOf(context.Principal);
        var stamp = context.Principal?.FindFirstValue(StampClaim);
        if (id is null || stamp is null)
        {
            await Reject(context);
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<EnglishNewsDbContext>();
        var current = await db.Members.AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => m.SecurityStamp)
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        if (current is null || current != stamp)
        {
            await Reject(context);
        }
    }

    private static async Task Reject(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(Scheme);
    }

    /// <summary>以指定成員簽發登入 cookie（取代目前的身分，也就是「切換成員」）。</summary>
    public static Task SignInAsync(this HttpContext http, Member member)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, member.Id.ToString()),
                new Claim(StampClaim, member.SecurityStamp),
            ],
            Scheme);
        return http.SignInAsync(Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
    }

    public static Task SignOutMemberAsync(this HttpContext http) => http.SignOutAsync(Scheme);

    /// <summary>
    /// 主體裡「成員身分」的成員 id；沒有成員身分回 null。授權政策會把管理員身分一起合併進主體，
    /// 所以只看成員 cookie 簽發的那個身分，不能拿管理員的 NameIdentifier 當成員 id。
    /// </summary>
    public static int? IdOf(ClaimsPrincipal? principal)
    {
        var identity = principal?.Identities.FirstOrDefault(i => i.AuthenticationType == Scheme && i.IsAuthenticated);
        return int.TryParse(identity?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
    }

    /// <summary>目前通過 PIN 驗證的成員 id。只能在要求身分的端點內使用。</summary>
    public static int CurrentMemberId(this HttpContext http) =>
        IdOf(http.User) ?? throw new InvalidOperationException("此端點必須要求成員身分");
}
