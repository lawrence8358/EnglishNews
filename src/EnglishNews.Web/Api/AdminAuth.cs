using System.Security.Claims;
using EnglishNews.Core.Admins;
using EnglishNews.Core.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

/// <summary>
/// 管理員身分：帳號密碼驗證成功後發 <c>en_admin</c> cookie，和家人的 PIN 身分（<see cref="MemberAuth"/>）分開。
/// 管理 API 掛上 <see cref="Policy"/>：沒有任何身分回 401；只有家人身分（不是管理員）回 403。
/// </summary>
public static class AdminAuth
{
    public const string Scheme = "admin";
    public const string CookieName = "en_admin";
    public const string Policy = "Admin";
    public const string Role = "admin";
    private const string StampClaim = "stamp";

    /// <summary>管理員登入的有效期限（滑動）：管理功能不常用，比家人的 60 天短。</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

    public static IServiceCollection AddAdminAuth(this IServiceCollection services)
    {
        services.AddAuthentication()
            .AddCookie(Scheme, options =>
            {
                options.Cookie.Name = CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = Lifetime;
                options.SlidingExpiration = true;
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

        // 同時帶上家人身分的 scheme：只有家人身分的請求才能和「完全沒登入」區分開來（403 對 401）
        services.AddAuthorization(options => options.AddPolicy(Policy, policy => policy
            .AddAuthenticationSchemes(Scheme, MemberAuth.Scheme)
            .RequireRole(Role)));
        return services;
    }

    /// <summary>cookie 簽發後密碼改過（安全戳記不同）或管理員不存在，這張 cookie 就不再有效。</summary>
    private static async Task ValidateAgainstDatabaseAsync(CookieValidatePrincipalContext context)
    {
        var stamp = context.Principal?.FindFirstValue(StampClaim);
        var db = context.HttpContext.RequestServices.GetRequiredService<EnglishNewsDbContext>();
        var current = stamp is null
            ? null
            : await db.Admins.AsNoTracking().OrderBy(a => a.Id).Select(a => a.SecurityStamp).FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        if (current is null || current != stamp)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(Scheme);
        }
    }

    public static Task SignInAdminAsync(this HttpContext http, Admin admin)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, admin.Id.ToString()),
                new Claim(ClaimTypes.Name, admin.Username),
                new Claim(ClaimTypes.Role, Role),
                new Claim(StampClaim, admin.SecurityStamp),
            ],
            Scheme);
        return http.SignInAsync(Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
    }

    public static Task SignOutAdminAsync(this HttpContext http) => http.SignOutAsync(Scheme);

    /// <summary>要求管理員身分的端點群組：沒登入 401、只有家人身分 403。</summary>
    public static TBuilder RequireAdmin<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(Policy);
}
