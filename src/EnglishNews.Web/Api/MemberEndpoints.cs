using EnglishNews.Core.Data;
using EnglishNews.Core.Members;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

/// <summary>API 的錯誤內容：<c>code</c> 給程式判斷，<c>message</c> 是可以直接顯示給家人看的繁體中文。</summary>
public sealed record ApiError(string Code, string Message);

public sealed record MemberDto(int Id, string Name, int AvatarIndex = 0);
public sealed record CreateMemberRequest(string? Name, string? Pin);
public sealed record SignInRequest(int MemberId, string? Pin);
public sealed record RenameRequest(string? Name);
public sealed record ChangeAvatarRequest(int AvatarIndex);
public sealed record ChangePinRequest(string? OldPin, string? NewPin);
public sealed record ConfirmPinRequest(string? Pin);
public sealed record SettingDto(string Key, string Value);
public sealed record SettingValueRequest(string? Value);

public static class MemberEndpoints
{
    private static readonly ApiError InvalidName = new("invalid-name", $"名稱不能空白，且最多 {MemberRules.NameMaxLength} 個字。");
    private static readonly ApiError InvalidPin = new("invalid-pin", "PIN 必須是 4 位數字。");
    private static readonly ApiError NameTaken = new("name-taken", "已經有人用這個名稱了，換一個吧。");
    private static readonly ApiError PinIncorrect = new("pin-incorrect", "PIN 不正確，請再試一次。");
    private static readonly ApiError MemberNotFound = new("member-not-found", "找不到這位成員。");
    private static readonly ApiError InvalidSettingKey = new("invalid-setting-key", "設定名稱只能用英數字、點、底線與連字號。");
    private static readonly ApiError InvalidSettingValue = new("invalid-setting-value", $"設定值最多 {MemberRules.SettingValueMaxLength} 個字。");

    /// <summary>
    /// 成員身分相關端點。
    /// 公開（不需身分）：成員清單、以 PIN 進入／登出（進入有 IP 速率限制）。新增成員要管理員身分。
    /// 需要身分：<c>/api/me</c> 群組——目前成員的資料、改名、改 PIN、刪除，以及所有個人資料。
    /// 之後的收藏、進度、作答、錯題、單字卡、筆記端點都加在 <see cref="MapMe"/> 回傳的群組上。
    /// </summary>
    public static RouteGroupBuilder MapMembers(this RouteGroupBuilder api)
    {
        api.MapGet("/members", async (EnglishNewsDbContext db, CancellationToken ct) =>
            await db.Members.AsNoTracking().OrderBy(m => m.Id).Select(m => new MemberDto(m.Id, m.Name, m.AvatarIndex)).ToListAsync(ct))
            .AllowAnonymous(); // 成員選擇畫面要列出成員

        api.MapPost("/members", async (CreateMemberRequest request, EnglishNewsDbContext db, IPasswordHasher<Member> hasher, CancellationToken ct) =>
        {
            if (!MemberRules.IsValidName(request.Name)) return Results.BadRequest(InvalidName);
            if (!MemberRules.IsValidPin(request.Pin)) return Results.BadRequest(InvalidPin);

            var name = request.Name!.Trim();
            if (await db.Members.AnyAsync(m => m.Name == name, ct)) return Results.Conflict(NameTaken);

            var member = new Member
            {
                Name = name,
                PinHash = string.Empty,
                SecurityStamp = NewStamp(),
                CreatedAt = DateTimeOffset.UtcNow,
                AvatarIndex = await db.Members.CountAsync(ct) % Member.DefaultAvatarCount,
            };
            member.PinHash = hasher.HashPassword(member, request.Pin!);
            db.Members.Add(member);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // 同時間有人用同名新增：唯一索引擋下
                return Results.Conflict(NameTaken);
            }
            return Results.Created($"/api/members/{member.Id}", new MemberDto(member.Id, member.Name, member.AvatarIndex));
        }).RequireAdmin(); // 公開部署：只有管理員能新增成員，否則任何人都能自己註冊後看到課程內容

        // 以 PIN 進入（也是「切換成員」：成功後 cookie 換成這位成員）
        api.MapPost("/session", async (SignInRequest request, HttpContext http, EnglishNewsDbContext db, PinGuard guard, CancellationToken ct) =>
        {
            var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == request.MemberId, ct);
            if (member is null) return Results.NotFound(MemberNotFound);
            if (!await guard.VerifyAsync(member, request.Pin, ct)) return Results.Json(PinIncorrect, statusCode: StatusCodes.Status401Unauthorized);

            await http.SignInAsync(member);
            return Results.Ok(new MemberDto(member.Id, member.Name, member.AvatarIndex));
        }).AllowAnonymous().RequireRateLimiting(PublicHosting.LoginRateLimitPolicy);

        api.MapDelete("/session", async (HttpContext http) =>
        {
            await http.SignOutMemberAsync();
            return Results.NoContent();
        }).AllowAnonymous();

        return api;
    }

    /// <summary>需要成員身分的端點群組（<c>/api/me</c>）。沒有通過 PIN 驗證一律 401。</summary>
    public static RouteGroupBuilder MapMe(this RouteGroupBuilder api)
    {
        var me = api.MapGroup("/me").RequireMember();

        me.MapPut("/avatar", (ChangeAvatarRequest request, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
            UpdateAvatarAsync(http.CurrentMemberId(), request, db, ct));

        me.MapGet("", async (HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var id = http.CurrentMemberId();
            var member = await db.Members.AsNoTracking().Where(m => m.Id == id).Select(m => new MemberDto(m.Id, m.Name, m.AvatarIndex)).FirstOrDefaultAsync(ct);
            return member is null ? Results.Unauthorized() : Results.Ok(member);
        });

        me.MapPut("", async (RenameRequest request, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            if (!MemberRules.IsValidName(request.Name)) return Results.BadRequest(InvalidName);
            var id = http.CurrentMemberId();
            var name = request.Name!.Trim();

            if (await db.Members.AnyAsync(m => m.Name == name && m.Id != id, ct)) return Results.Conflict(NameTaken);
            var member = await db.Members.FirstOrDefaultAsync(m => m.Id == id, ct);
            if (member is null) return Results.Unauthorized();

            member.Name = name;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                return Results.Conflict(NameTaken);
            }
            return Results.Ok(new MemberDto(member.Id, member.Name, member.AvatarIndex));
        });

        // 修改 PIN：必須輸入舊 PIN。換 PIN 會讓其他裝置上的舊登入失效，目前這台重新簽發
        me.MapPost("/pin", async (ChangePinRequest request, HttpContext http, EnglishNewsDbContext db, PinGuard guard, IPasswordHasher<Member> hasher, CancellationToken ct) =>
        {
            if (!MemberRules.IsValidPin(request.NewPin)) return Results.BadRequest(InvalidPin);
            var member = await db.Members.FirstOrDefaultAsync(m => m.Id == http.CurrentMemberId(), ct);
            if (member is null) return Results.Unauthorized();
            if (!await guard.VerifyAsync(member, request.OldPin, ct)) return Results.Json(PinIncorrect, statusCode: StatusCodes.Status403Forbidden);

            member.PinHash = hasher.HashPassword(member, request.NewPin!);
            member.SecurityStamp = NewStamp();
            await db.SaveChangesAsync(ct);

            await http.SignInAsync(member);
            return Results.NoContent();
        });

        // 刪除成員：連同個人資料一併刪除，所以要再輸入一次 PIN 確認
        me.MapDelete("", async ([FromBody] ConfirmPinRequest request, HttpContext http, EnglishNewsDbContext db, PinGuard guard, CancellationToken ct) =>
        {
            var member = await db.Members.FirstOrDefaultAsync(m => m.Id == http.CurrentMemberId(), ct);
            if (member is null) return Results.Unauthorized();
            if (!await guard.VerifyAsync(member, request.Pin, ct)) return Results.Json(PinIncorrect, statusCode: StatusCodes.Status403Forbidden);

            db.Members.Remove(member); // 個人資料由資料庫外鍵 cascade 一併刪除
            await db.SaveChangesAsync(ct);
            guard.Forget(member.Id);
            await http.SignOutMemberAsync();
            return Results.NoContent();
        });

        // 個人設定（個人資料的基礎範例）：每個成員各自一份，互相看不到也覆蓋不到
        var settings = me.MapGroup("/settings");

        settings.MapGet("", async (HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var id = http.CurrentMemberId();
            return await db.MemberSettings.AsNoTracking()
                .Where(s => s.MemberId == id)
                .OrderBy(s => s.Key)
                .Select(s => new SettingDto(s.Key, s.Value))
                .ToListAsync(ct);
        });

        settings.MapGet("/{key}", async (string key, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var id = http.CurrentMemberId();
            var setting = await db.MemberSettings.AsNoTracking()
                .Where(s => s.MemberId == id && s.Key == key)
                .Select(s => new SettingDto(s.Key, s.Value))
                .FirstOrDefaultAsync(ct);
            return setting is null ? Results.NotFound() : Results.Ok(setting);
        });

        settings.MapPut("/{key}", async (string key, SettingValueRequest request, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            if (!MemberRules.IsValidSettingKey(key)) return Results.BadRequest(InvalidSettingKey);
            var value = request.Value ?? string.Empty;
            if (value.Length > MemberRules.SettingValueMaxLength) return Results.BadRequest(InvalidSettingValue);

            var id = http.CurrentMemberId();
            var setting = await db.MemberSettings.FirstOrDefaultAsync(s => s.MemberId == id && s.Key == key, ct);
            if (setting is null)
            {
                db.MemberSettings.Add(new MemberSetting { MemberId = id, Key = key, Value = value, UpdatedAt = DateTimeOffset.UtcNow });
            }
            else
            {
                setting.Value = value;
                setting.UpdatedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new SettingDto(key, value));
        });

        return me;
    }

    internal static async Task<IResult> UpdateAvatarAsync(int id, ChangeAvatarRequest request, EnglishNewsDbContext db, CancellationToken ct)
    {
        if (request.AvatarIndex < 0 || request.AvatarIndex >= Member.AvatarCount)
            return Results.BadRequest(new ApiError("invalid-avatar", "請選擇清單中的頭像。"));
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (member is null) return Results.NotFound(MemberNotFound);
        member.AvatarIndex = request.AvatarIndex;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new MemberDto(member.Id, member.Name, member.AvatarIndex));
    }

    private static string NewStamp() => Guid.NewGuid().ToString("N");
}
