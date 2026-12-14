using EnglishNews.Core;
using EnglishNews.Core.Data;
using EnglishNews.Core.Reviewing;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

public sealed record AddFlashcardRequest(string? Word);

/// <summary>單字卡與它的複習排程：dueAt 是下次複習時間，intervalDays 是目前的間隔，lapses 是累計忘記的次數。</summary>
public sealed record FlashcardResponse(
    int Id, int LessonId, string Word, string? Definition, string? Example, DateTime CreatedAt,
    DateTime DueAt, int IntervalDays, int Repetitions, int Lapses, DateTime? LastReviewedAt);

public sealed record ReviewFlashcardRequest(bool? Remembered = null, string? Rating = null);

/// <summary>
/// 今天的單字卡複習：cards 是今天到期的卡（最早到期的在前）；沒有到期的卡時 nextDueAt 是最近一張卡的下次到期時間
/// （沒有任何單字卡時為 null）。totalCount 是我的單字卡總數。
/// </summary>
public sealed record FlashcardReviewResponse(int DueCount, int TotalCount, DateTime? NextDueAt, List<FlashcardResponse> Cards,
    Dictionary<int, Dictionary<string, int>>? Intervals = null);

/// <summary>作答後的卡片；dueToday 表示這張卡今天還會再出現（不記得，或間隔還沒跨日）。</summary>
public sealed record FlashcardReviewResult(FlashcardResponse Card, bool DueToday);

public static class FlashcardEndpoints
{
    private static readonly ApiError InvalidWord = new("invalid-word", "請指定要加入單字卡的單字。");
    private static readonly ApiError InvalidReview = new("invalid-review", "請選擇再一次、有點難、記得或很簡單。");
    private static readonly ApiError WordNotInLesson = new("word-not-in-lesson", "這個字不在本課的單字表裡。");

    /// <summary>
    /// 我的單字卡（<c>/api/me/...</c>，需要成員身分）。卡片只來自課程自己的單字表，不接外部字典；每位成員各自一份。
    /// </summary>
    public static RouteGroupBuilder MapPersonalFlashcards(this RouteGroupBuilder me)
    {
        // 我的單字卡（新到舊）；可用 lessonId 只看某一課（課文頁用來顯示哪些字已經加入）
        me.MapGet("/flashcards", async (int? lessonId, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var memberId = http.CurrentMemberId();
            var query = db.Flashcards.AsNoTracking().Where(c => c.MemberId == memberId);
            if (lessonId is { } lesson) query = query.Where(c => c.LessonId == lesson);
            var cards = await query.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).ToListAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(cards.Select(ToResponse));
        });

        // 把本課單字表中的字加入我的單字卡。重複加入是冪等的：已經有就回既有的卡（200），第一次加入回 201。
        me.MapPost("/lessons/{id:int}/flashcards", async (int id, AddFlashcardRequest request, HttpContext http, EnglishNewsDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var word = request.Word?.Trim();
            if (string.IsNullOrEmpty(word)) return Results.BadRequest(InvalidWord);
            var memberId = http.CurrentMemberId();
            var now = time.GetUtcNow().UtcDateTime;

            if (!await db.Lessons.AnyAsync(l => l.Id == id, ct)) return Results.NotFound(new ApiError("lesson_not_found", "找不到這一課"));
            var entry = await db.LessonVocabulary.AsNoTracking().FirstOrDefaultAsync(w => w.LessonId == id && w.Word == word, ct);
            if (entry is null)
            {
                // 單字不分大小寫（與單字卡的唯一索引一致）
                var lower = word.ToLowerInvariant();
                entry = await db.LessonVocabulary.AsNoTracking().FirstOrDefaultAsync(w => w.LessonId == id && w.Word.ToLower() == lower, ct);
            }
            if (entry is null) return Results.BadRequest(WordNotInLesson);

            var existing = await FindAsync(db, memberId, id, entry.Word, ct);
            if (existing is not null) return Results.Ok(ToResponse(existing));

            db.Flashcards.Add(new Flashcard
            {
                MemberId = memberId,
                LessonId = id,
                Word = entry.Word,
                Definition = entry.Definition,
                Example = entry.Example,
                CreatedAt = now,
                DueAt = now, // 新加入的卡馬上到期，今天就能複習
            });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // 同一位成員在兩個裝置同時加入：唯一索引擋下後，回已經存在的那張卡
                db.ChangeTracker.Clear();
                var raced = await FindAsync(db, memberId, id, entry.Word, ct);
                if (raced is not null) return Results.Ok(ToResponse(raced));
                throw;
            }
            var created = (await FindAsync(db, memberId, id, entry.Word, ct))!;
            return Results.Created($"/api/me/flashcards?lessonId={id}", ToResponse(created));
        });

        // 今天要複習的單字卡：只出今天到期的（含新加入的），最早到期的在前
        me.MapGet("/flashcards/review", async (HttpContext http, EnglishNewsDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var memberId = http.CurrentMemberId();
            var endOfToday = FlashcardScheduler.EndOfToday(time.GetUtcNow().UtcDateTime, time.LocalTimeZone);
            var mine = db.Flashcards.AsNoTracking().Where(c => c.MemberId == memberId);

            var due = await mine.Where(c => c.DueAt < endOfToday).OrderBy(c => c.DueAt).ThenBy(c => c.Id).ToListAsync(ct);
            var total = await mine.CountAsync(ct);
            DateTime? next = null;
            if (due.Count == 0 && total > 0) next = await mine.MinAsync(c => c.DueAt, ct);

            http.Response.Headers.CacheControl = "no-store";
            var intervals = due.ToDictionary(c => c.Id, c => new[] { "again", "hard", "good", "easy" }.ToDictionary(r => r,
                r => FlashcardScheduler.Review(new(c.Repetitions, c.IntervalDays, c.EaseFactor, c.Lapses, c.DueAt), r,
                    time.GetUtcNow().UtcDateTime, time.LocalTimeZone).IntervalDays));
            return Results.Ok(new FlashcardReviewResponse(due.Count, total, next, [.. due.Select(ToResponse)], intervals));
        });

        // 作答：記得（隔越來越久才再出現）或不記得（縮短並今天再出現），回傳新的下次複習時間
        me.MapPost("/flashcards/{id:int}/review", async (int id, ReviewFlashcardRequest request, HttpContext http, EnglishNewsDbContext db, TimeProvider time, ILearningActivityRecorder activity, CancellationToken ct) =>
        {
            if (request.Rating is not null && request.Rating is not ("again" or "hard" or "good" or "easy")) return Results.BadRequest(InvalidReview);
            if (request.Rating is null && request.Remembered is null) return Results.BadRequest(InvalidReview);
            var rating = request.Rating ?? (request.Remembered == true ? "good" : "again");
            var remembered = rating != "again";
            var memberId = http.CurrentMemberId();
            // 只找自己的卡：別人的卡一律當作不存在
            var card = await db.Flashcards.FirstOrDefaultAsync(c => c.Id == id && c.MemberId == memberId, ct);
            if (card is null) return Results.NotFound(new ApiError("flashcard_not_found", "找不到這張單字卡"));

            var now = time.GetUtcNow().UtcDateTime;
            var next = FlashcardScheduler.Review(
                new FlashcardSchedule(card.Repetitions, card.IntervalDays, card.EaseFactor, card.Lapses, card.DueAt),
                rating, now, time.LocalTimeZone);
            card.Repetitions = next.Repetitions;
            card.IntervalDays = next.IntervalDays;
            card.EaseFactor = next.EaseFactor;
            card.Lapses = next.Lapses;
            card.DueAt = next.DueAt;
            card.LastReviewedAt = now;
            // 每次作答都算進學習統計（連續天數、正確率；source=flashcard）：與卡片排程在同一次儲存，不會只存一半
            await activity.RecordAsync(memberId, "flashcard", remembered ? 1 : 0, 1, ct);

            return Results.Ok(new FlashcardReviewResult(ToResponse(card), next.DueAt < FlashcardScheduler.EndOfToday(now, time.LocalTimeZone)));
        });

        return me;
    }

    private static Task<Flashcard?> FindAsync(EnglishNewsDbContext db, int memberId, int lessonId, string word, CancellationToken ct) =>
        db.Flashcards.AsNoTracking().FirstOrDefaultAsync(c => c.MemberId == memberId && c.LessonId == lessonId && c.Word == word, ct);

    private static FlashcardResponse ToResponse(Flashcard c) => new(
        c.Id, c.LessonId, c.Word, c.Definition, c.Example, c.CreatedAt, c.DueAt, c.IntervalDays, c.Repetitions, c.Lapses, c.LastReviewedAt);
}
