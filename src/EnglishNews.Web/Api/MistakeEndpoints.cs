using EnglishNews.Core.Data;
using EnglishNews.Core.Exercises;
using EnglishNews.Core.Members;
using Microsoft.EntityFrameworkCore;
using EnglishNews.Core;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Text.Json;

namespace EnglishNews.Web.Api;

public sealed record MistakeSettingsResponse(int RequiredCorrect);
public sealed record MistakePracticeRequest(string? Response);
public sealed record MistakePracticeResponse(QuestionResultResponse Result, int ConsecutiveCorrect, int RequiredCorrect, bool Removed, string ReviewToken);
public sealed record CompleteMistakeReviewRequest(IReadOnlyList<string>? ReviewTokens);

public static class MistakeEndpoints
{
    private const string SettingKey = "mistakes.required-correct";
    private const string ReviewPurpose = "EnglishNews.MistakeReview.v1";
    private sealed record ReviewReceipt(int MemberId, int QuestionId, bool Correct, DateTime IssuedAt);

    private static async Task<int> RequiredCorrectAsync(EnglishNewsDbContext db, int memberId, CancellationToken ct)
    {
        var value = await db.MemberSettings.Where(s => s.MemberId == memberId && s.Key == SettingKey).Select(s => s.Value).SingleOrDefaultAsync(ct);
        return int.TryParse(value, out var count) && count is >= 1 and <= 10 ? count : 2;
    }

    public static void MapMistakePractice(this RouteGroupBuilder me)
    {
        // 只在完成本輪時寫入統計。分數取自伺服器批改後的加密憑證，不接受前端自行宣告分數。
        me.MapPost("/mistakes/reviews", async (CompleteMistakeReviewRequest request, HttpContext http,
            IDataProtectionProvider protection, ILearningActivityRecorder activity, TimeProvider time, CancellationToken ct) =>
        {
            var tokens = request.ReviewTokens ?? [];
            if (tokens.Count > 10000) return Results.BadRequest(new ApiError("invalid_review", "一輪最多複習 10000 題，請縮小篩選範圍。"));
            var memberId = http.CurrentMemberId();
            var now = time.GetUtcNow().UtcDateTime;
            var receipts = new List<ReviewReceipt>();
            var protector = protection.CreateProtector(ReviewPurpose);
            try
            {
                foreach (var token in tokens)
                {
                    if (string.IsNullOrEmpty(token) || token.Length > 2000) throw new CryptographicException();
                    var receipt = JsonSerializer.Deserialize<ReviewReceipt>(protector.Unprotect(token));
                    if (receipt is null || receipt.MemberId != memberId || receipt.IssuedAt > now || now - receipt.IssuedAt > TimeSpan.FromDays(1))
                        throw new CryptographicException();
                    receipts.Add(receipt);
                }
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                return Results.BadRequest(new ApiError("invalid_review", "本輪複習紀錄已失效，請返回錯題本重新開始；已完成的批改仍會保留。"));
            }
            if (receipts.Select(r => r.QuestionId).Distinct().Count() != receipts.Count)
                return Results.BadRequest(new ApiError("invalid_review", "同一輪不能重複計算同一題。"));
            if (receipts.Count > 0) await activity.RecordAsync(memberId, "mistakes", receipts.Count(r => r.Correct), receipts.Count, ct);
            return Results.NoContent();
        });
        me.MapGet("/mistakes/settings", async (HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new MistakeSettingsResponse(await RequiredCorrectAsync(db, http.CurrentMemberId(), ct)));
        });
        me.MapPut("/mistakes/settings", async (MistakeSettingsResponse request, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            if (request.RequiredCorrect is < 1 or > 10) return Results.BadRequest(new ApiError("invalid_threshold", "請設定連續答對 1 到 10 次後移出錯題本。"));
            var memberId = http.CurrentMemberId();
            var setting = await db.MemberSettings.SingleOrDefaultAsync(s => s.MemberId == memberId && s.Key == SettingKey, ct);
            if (setting is null)
            {
                setting = new MemberSetting { MemberId = memberId, Key = SettingKey };
                db.MemberSettings.Add(setting);
            }
            setting.Value = request.RequiredCorrect.ToString(System.Globalization.CultureInfo.InvariantCulture);
            setting.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(request);
        });
        // 只取目前成員仍在錯題本的一題；不回傳答案，其他題目不會被當成空白作答。
        me.MapGet("/mistakes/{questionId:int}/practice", async (int questionId, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var memberId = http.CurrentMemberId();
            var mistake = await db.ExerciseMistakes.AsNoTracking().Include(m => m.Question)
                .SingleOrDefaultAsync(m => m.MemberId == memberId && m.QuestionId == questionId, ct);
            if (mistake?.Question is not { } q) return Results.NotFound(new ApiError("mistake_not_found", "這一題已不在你的錯題本，請重新載入。"));
            var e = await db.Exercises.AsNoTracking().SingleAsync(e => e.Id == q.ExerciseId, ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new ExerciseResponse(e.Id, ExerciseKinds.Name(e.Kind), q.Answers.Count > 0, e.WordBank,
                [new(q.Position, q.Prompt, q.Hint, q.Options, q.After, q.AudioPath is null ? null : $"/api/exercises/{e.Id}/questions/{q.Position}/audio", q.Suffix)],
                e.Ending, e.AudioPath is null ? null : $"/api/exercises/{e.Id}/audio"));
        });
        me.MapPost("/mistakes/{questionId:int}/practice", async (int questionId, MistakePracticeRequest request, HttpContext http, EnglishNewsDbContext db, TimeProvider time, IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var response = request.Response ?? string.Empty;
            if (response.Length > ExerciseRules.ResponseMaxLength) return Results.BadRequest(new ApiError("response_too_long", $"作答最多 {ExerciseRules.ResponseMaxLength} 個字。"));
            var memberId = http.CurrentMemberId();
            var mistake = await db.ExerciseMistakes.Include(m => m.Question)
                .SingleOrDefaultAsync(m => m.MemberId == memberId && m.QuestionId == questionId, ct);
            if (mistake?.Question is not { } q) return Results.NotFound(new ApiError("mistake_not_found", "這一題已不在你的錯題本，請重新載入。"));
            if (q.Answers.Count == 0) return Results.Conflict(new ApiError("no_answers", "此題沒有答案，暫時不能對答案。"));
            var kind = await db.Exercises.Where(e => e.Id == q.ExerciseId).Select(e => e.Kind).SingleAsync(ct);
            var verdict = AnswerChecker.Check(kind, q.Position, q.Answers, response);
            mistake.ConsecutiveCorrect = verdict.Correct == true ? mistake.ConsecutiveCorrect + 1 : 0;
            if (verdict.Correct == false)
            {
                mistake.WrongCount++;
                mistake.LastResponse = response;
                mistake.LastWrongAt = time.GetUtcNow().UtcDateTime;
            }
            var required = await RequiredCorrectAsync(db, memberId, ct);
            var removed = mistake.ConsecutiveCorrect >= required;
            if (removed) db.ExerciseMistakes.Remove(mistake);
            await db.SaveChangesAsync(ct);
            var token = protection.CreateProtector(ReviewPurpose).Protect(JsonSerializer.Serialize(new ReviewReceipt(memberId, questionId, verdict.Correct == true, time.GetUtcNow().UtcDateTime)));
            return Results.Ok(new MistakePracticeResponse(new(q.Position, response, verdict.Correct, verdict.Answers,
                verdict.Marks is null ? null : [.. verdict.Marks.Select(m => new WordMarkResponse(m.Status, m.Text, m.Expected))]), mistake.ConsecutiveCorrect, required, removed, token));
        });
    }
}
