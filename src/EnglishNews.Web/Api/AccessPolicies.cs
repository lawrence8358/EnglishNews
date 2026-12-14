using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace EnglishNews.Web.Api;

/// <summary>
/// 站台的授權預設：<c>/api</c> 底下的端點一律預設要求「成員或管理員」身分，
/// 只有明確標上 <c>AllowAnonymous</c> 的端點（登入、首次設定、成員選擇、健康檢查）才不需要身分。
/// 新增 /api 端點忘了標授權時，結果是 401 而不是公開，而且 <c>RouteAuthorizationTests</c> 會因為端點不在白名單而失敗。
/// </summary>
public static class AccessPolicies
{
    /// <summary>成員或管理員任一種身分都可以：課程清單、課程內容、單字、練習題、句子與媒體檔。</summary>
    public const string Content = "Content";

    /// <summary>只有通過 PIN 驗證的成員（個人資料）。管理員不是家庭成員，不能以管理員身分存取 <c>/api/me</c>。</summary>
    public const string Member = "Member";

    public static IServiceCollection AddAccessPolicies(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            // 不設 FallbackPolicy：它也會套在「沒有對應端點」的請求上，不存在的靜態檔會變成 401 而不是 404。
            // /api 以外的端點（robots.txt、前端頁面）本來就是公開的，/api 靠群組預設要求身分
            options.AddPolicy(Content, ContentPolicy());
            // /api 群組的 Content 政策會讓管理員身分一起被驗證（合併後的主體同時帶著兩個身分），
            // 所以個人資料端點要明確檢查「有成員身分」，不能只看「已驗證」
            options.AddPolicy(Member, policy => policy
                .AddAuthenticationSchemes(MemberAuth.Scheme)
                .AddRequirements(new MemberIdentityRequirement()));
        });
        services.AddSingleton<IAuthorizationHandler, MemberIdentityHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, MemberChallengeResultHandler>();
        return services;
    }

    /// <summary>主體裡要有成員身分（不只是「已驗證」：管理員身分也會被合併進來）。</summary>
    private sealed class MemberIdentityRequirement : IAuthorizationRequirement;

    private sealed class MemberIdentityHandler : AuthorizationHandler<MemberIdentityRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, MemberIdentityRequirement requirement)
        {
            if (MemberAuth.IdOf(context.User) is not null) context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// 沒有成員身分（沒登入、或只有管理員身分）一律回 401，而不是 403：和以前「只驗證成員 cookie」時的行為一致，
    /// 前端收到 401 才會導向成員選擇。
    /// </summary>
    private sealed class MemberChallengeResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _default = new();

        public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
        {
            if (authorizeResult.Forbidden && authorizeResult.AuthorizationFailure!.FailedRequirements.OfType<MemberIdentityRequirement>().Any())
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }
            return _default.HandleAsync(next, context, policy, authorizeResult);
        }
    }

    private static AuthorizationPolicy ContentPolicy() => new AuthorizationPolicyBuilder(MemberAuth.Scheme, AdminAuth.Scheme)
        .RequireAuthenticatedUser()
        .Build();

    /// <summary>要求成員身分（沒有通過 PIN 驗證回 401）。</summary>
    public static TBuilder RequireMember<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(Member);

    /// <summary>要求成員或管理員身分（沒有任何身分回 401）。</summary>
    public static TBuilder RequireContentAccess<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(Content);
}
