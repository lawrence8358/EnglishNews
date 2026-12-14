using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using EnglishNews.Core.Data;
using EnglishNews.Core.Media;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnglishNews.Web.Api;

public sealed class AlignerAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "aligner";
    public const string Policy = "Aligner";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();
        var token = header[7..];
        if (token.Length != 64) return AuthenticateResult.Fail("權杖無效");
        var db = Context.RequestServices.GetRequiredService<EnglishNewsDbContext>();
        var hash = AudioTimingRules.Hash(Encoding.UTF8.GetBytes(token));
        var found = await db.AlignerTokens.SingleOrDefaultAsync(t => t.Hash == hash && t.DisabledAt == null, Context.RequestAborted);
        if (found is null) return AuthenticateResult.Fail("權杖無效");
        found.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Context.RequestAborted);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, found.Id.ToString())], SchemeName)), SchemeName));
    }
}
