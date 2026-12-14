using System.Security.Claims;
using EnglishNews.Core.Admins;
using EnglishNews.Core.Data;
using EnglishNews.Core.Members;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

/// <summary>目前的管理員狀態：還沒設定管理員（需要首次設定）、目前這個瀏覽器是否以管理員登入。</summary>
public sealed record AdminStatusResponse(bool SetupRequired, bool SignedIn, string? Username);

public sealed record AdminCredentialsRequest(string? Username, string? Password);
public sealed record ChangeAdminPasswordRequest(string? OldPassword, string? NewPassword);
public sealed record ResetPinRequest(string? Pin);
public sealed record AdminMemberDto(int Id, string Name, DateTimeOffset CreatedAt, int AvatarIndex = 0);

public static class AdminEndpoints
{
    private static readonly ApiError InvalidUsername = new("invalid-username", $"帳號只能用英數字、點、底線與連字號，最多 {AdminRules.UsernameMaxLength} 個字。");
    private static readonly ApiError InvalidPassword = new("invalid-password", $"密碼至少要 {AdminRules.PasswordMinLength} 個字元。");
    private static readonly ApiError InvalidPin = new("invalid-pin", "PIN 必須是 4 位數字。");
    private static readonly ApiError AdminExists = new("admin-exists", "已經設定過管理員了，請改用管理員登入。");
    private static readonly ApiError CredentialsIncorrect = new("credentials-incorrect", "帳號或密碼不正確，請再試一次。");
    private static readonly ApiError PasswordIncorrect = new("password-incorrect", "目前的密碼不正確，請再試一次。");
    private static readonly ApiError MemberNotFound = new("member-not-found", "找不到這位成員。");

    /// <summary>
    /// 管理員端點。公開：狀態、首次設定（只有還沒有管理員時可用）、登入／登出（首次設定與登入有 IP 速率限制）。
    /// 需要管理員身分（<see cref="AdminAuth.Policy"/>）：成員清單、重設 PIN、刪除成員、改自己的密碼。
    /// </summary>
    public static RouteGroupBuilder MapAdmin(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin");

        admin.MapGet("/status", async (HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var setupRequired = !await db.Admins.AnyAsync(ct);
            var result = await http.AuthenticateAsync(AdminAuth.Scheme);
            var username = result.Succeeded ? result.Principal!.FindFirstValue(ClaimTypes.Name) : null;
            return Results.Ok(new AdminStatusResponse(setupRequired, username is not null, username));
        }).AllowAnonymous();

        // 首次設定：只有系統裡還沒有管理員時可用，建好後自動以該管理員登入；之後再呼叫一律 409
        admin.MapPost("/setup", async (AdminCredentialsRequest request, HttpContext http, EnglishNewsDbContext db, IPasswordHasher<Admin> hasher, CancellationToken ct) =>
        {
            if (await db.Admins.AnyAsync(ct)) return Results.Conflict(AdminExists);
            var username = request.Username?.Trim();
            if (!AdminRules.IsValidUsername(username)) return Results.BadRequest(InvalidUsername);
            if (!AdminRules.IsValidPassword(request.Password)) return Results.BadRequest(InvalidPassword);

            var account = new Admin
            {
                Username = username!,
                PasswordHash = string.Empty,
                SecurityStamp = NewStamp(),
                CreatedAt = DateTimeOffset.UtcNow,
            };
            account.PasswordHash = hasher.HashPassword(account, request.Password!);
            db.Admins.Add(account);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // 同時間有人先設定了：主鍵固定為 1，後來的被擋下
                return Results.Conflict(AdminExists);
            }

            await http.SignInAdminAsync(account);
            return Results.Created("/api/admin/status", new AdminStatusResponse(false, true, account.Username));
        }).AllowAnonymous().RequireRateLimiting(PublicHosting.LoginRateLimitPolicy);

        admin.MapPost("/session", async (AdminCredentialsRequest request, HttpContext http, EnglishNewsDbContext db, AdminPasswordGuard guard, CancellationToken ct) =>
        {
            var account = await db.Admins.AsNoTracking().OrderBy(a => a.Id).FirstOrDefaultAsync(ct);
            if (!await guard.VerifyAsync(account, request.Username?.Trim(), request.Password, ct))
            {
                return Results.Json(CredentialsIncorrect, statusCode: StatusCodes.Status401Unauthorized);
            }

            await http.SignInAdminAsync(account!);
            return Results.Ok(new AdminStatusResponse(false, true, account!.Username));
        }).AllowAnonymous().RequireRateLimiting(PublicHosting.LoginRateLimitPolicy);

        admin.MapDelete("/session", async (HttpContext http) =>
        {
            await http.SignOutAdminAsync();
            return Results.NoContent();
        }).AllowAnonymous();

        var secured = admin.MapGroup("").RequireAdmin();

        // 改自己的密碼：要輸入目前的密碼；其他裝置上的舊登入失效，目前這台重新簽發
        secured.MapPost("/password", async (ChangeAdminPasswordRequest request, HttpContext http, EnglishNewsDbContext db, AdminPasswordGuard guard, IPasswordHasher<Admin> hasher, CancellationToken ct) =>
        {
            if (!AdminRules.IsValidPassword(request.NewPassword)) return Results.BadRequest(InvalidPassword);
            var account = await db.Admins.OrderBy(a => a.Id).FirstOrDefaultAsync(ct);
            if (account is null) return Results.Unauthorized();
            if (!await guard.VerifyPasswordAsync(account, request.OldPassword, ct)) return Results.Json(PasswordIncorrect, statusCode: StatusCodes.Status403Forbidden);

            account.PasswordHash = hasher.HashPassword(account, request.NewPassword!);
            account.SecurityStamp = NewStamp();
            await db.SaveChangesAsync(ct);

            await http.SignInAdminAsync(account);
            return Results.NoContent();
        });

        secured.MapGet("/members", async (EnglishNewsDbContext db, CancellationToken ct) =>
            await db.Members.AsNoTracking().OrderBy(m => m.Id).Select(m => new AdminMemberDto(m.Id, m.Name, m.CreatedAt, m.AvatarIndex)).ToListAsync(ct));

        secured.MapPut("/members/{id:int}/avatar", (int id, ChangeAvatarRequest request, EnglishNewsDbContext db, CancellationToken ct) =>
            MemberEndpoints.UpdateAvatarAsync(id, request, db, ct));

        // 替成員設定新的 PIN（成員忘記時）：舊的學習資料都保留；其他裝置上的舊登入失效；清掉輸錯的延遲計數
        secured.MapPost("/members/{id:int}/pin", async (int id, ResetPinRequest request, EnglishNewsDbContext db, IPasswordHasher<Member> hasher, PinGuard guard, CancellationToken ct) =>
        {
            if (!MemberRules.IsValidPin(request.Pin)) return Results.BadRequest(InvalidPin);
            var member = await db.Members.FirstOrDefaultAsync(m => m.Id == id, ct);
            if (member is null) return Results.NotFound(MemberNotFound);

            member.PinHash = hasher.HashPassword(member, request.Pin!);
            member.SecurityStamp = NewStamp();
            await db.SaveChangesAsync(ct);
            guard.Forget(member.Id);
            return Results.NoContent();
        });

        // 刪除成員：個人資料由資料庫外鍵 cascade 一併刪除
        secured.MapDelete("/members/{id:int}", async (int id, EnglishNewsDbContext db, PinGuard guard, CancellationToken ct) =>
        {
            var member = await db.Members.FirstOrDefaultAsync(m => m.Id == id, ct);
            if (member is null) return Results.NotFound(MemberNotFound);

            db.Members.Remove(member);
            await db.SaveChangesAsync(ct);
            guard.Forget(member.Id);
            return Results.NoContent();
        });

        return api;
    }

    private static string NewStamp() => Guid.NewGuid().ToString("N");
}
