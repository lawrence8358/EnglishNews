using System.Net;
using System.Threading.RateLimiting;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EnglishNews.Web;

/// <summary>反向代理設定（<c>EnglishNews:Proxy</c>）：只信任列出的代理送來的 X-Forwarded-For／X-Forwarded-Proto。</summary>
public sealed class ProxyOptions
{
    public const string SectionName = "EnglishNews:Proxy";

    /// <summary>信任的代理 IP（精確比對）。沒設定任何代理時，只信任本機（loopback）。</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>信任的代理網段（CIDR，例如 <c>172.16.0.0/12</c>）。</summary>
    public string[] KnownNetworks { get; set; } = [];

    /// <summary>最多處理幾層代理（X-Forwarded-For 從右邊數回來幾個位址）。預設 1：只有一層反向代理。</summary>
    public int ForwardLimit { get; set; } = 1;
}

/// <summary>登入類端點（成員 PIN、管理員）依來源 IP 的速率限制（<c>EnglishNews:LoginRateLimit</c>）。</summary>
public sealed class LoginRateLimitOptions
{
    public const string SectionName = "EnglishNews:LoginRateLimit";

    /// <summary>每個時間窗內，同一個 IP 最多幾次登入嘗試（不論成功失敗）。</summary>
    public int PermitLimit { get; set; } = 10;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// 公開部署需要的主機設定：站台前面有 Cloudflare 與反向代理時，仍能取得正確的用戶端 IP 與 https 狀態；
/// 全站禁止搜尋引擎收錄；登入端點依 IP 限速。HTTPS 重新導向交給反向代理，程式內不強制。
/// </summary>
public static class PublicHosting
{
    public const string LoginRateLimitPolicy = "login";

    public static IServiceCollection AddPublicHosting(this IServiceCollection services)
    {
        services.AddOptions<ProxyOptions>().BindConfiguration(ProxyOptions.SectionName);
        services.AddOptions<LoginRateLimitOptions>().BindConfiguration(LoginRateLimitOptions.SectionName);

        services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<ProxyOptions>>((forwarded, proxy) =>
        {
            forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            forwarded.ForwardLimit = proxy.Value.ForwardLimit;
            // 預設只信任 loopback；設定了代理清單才加上去（不要信任任意來源的 X-Forwarded-*，否則可以偽造 IP 繞過速率限制）
            foreach (var address in proxy.Value.KnownProxies)
            {
                forwarded.KnownProxies.Add(IPAddress.Parse(address));
            }
            foreach (var network in proxy.Value.KnownNetworks)
            {
                forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimitPolicy, http =>
            {
                var limit = http.RequestServices.GetRequiredService<IOptions<LoginRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit.PermitLimit,
                        Window = limit.Window,
                        QueueLimit = 0,
                    });
            });
            options.OnRejected = async (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                await http.Response.WriteAsJsonAsync(
                    new ApiError("too-many-requests", "登入嘗試太頻繁了，請稍候一分鐘再試。"),
                    cancellationToken);
            };
        });
        return services;
    }

    /// <summary>請放在最前面：後面的中介軟體（速率限制、cookie 的 Secure 判斷）才會看到代理轉述後的 IP 與協定。</summary>
    public static IApplicationBuilder UsePublicHosting(this IApplicationBuilder app)
    {
        app.UseForwardedHeaders();
        app.Use(async (context, next) =>
        {
            // 站台不公開收錄：每個回應（API、靜態檔、前端頁面）都帶 noindex
            context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            await next(context);
        });
        return app;
    }

    /// <summary>robots.txt：禁止所有爬蟲抓取任何路徑。</summary>
    public static IEndpointRouteBuilder MapRobots(this IEndpointRouteBuilder app)
    {
        app.MapGet("/robots.txt", () => Results.Text("User-agent: *\nDisallow: /\n", "text/plain; charset=utf-8"))
            .AllowAnonymous();
        return app;
    }
}
