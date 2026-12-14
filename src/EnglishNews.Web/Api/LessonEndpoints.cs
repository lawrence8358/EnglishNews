using EnglishNews.Core.Data;
using EnglishNews.Core.Exercises;
using EnglishNews.Core.Lessons;
using EnglishNews.Core.Parsing;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

public sealed record LessonSummaryResponse(int Id, DateOnly Date, string Slug, string Title, string Summary, string Difficulty);
public sealed record PersonalLessonResponse(int Id, DateOnly Date, string Slug, string Title, string Summary, string Difficulty, bool IsFavorite, int Progress, string? ImageUrl = null);

/// <summary>課程頁標頭與難度切換需要的資訊。</summary>
/// <param name="Levels">這一課有的難度（Easier 0–3、Harder 4–6）。</param>
/// <param name="DefaultLevel">沒有指定難度時顯示的難度（主課程頁的 Level 3／6）。</param>
/// <param name="ContentStatus"><c>Ready</c>、<c>Pending</c>（還沒抓到課文）或 <c>Failed</c>（解析失敗）。</param>
/// <param name="ContentError">解析失敗的原因。</param>
public sealed record LessonDetailResponse(
    int Id,
    DateOnly Date,
    string Slug,
    string Title,
    string Summary,
    string Difficulty,
    IReadOnlyList<int> Levels,
    int DefaultLevel,
    string ContentStatus,
    string? ContentError);

/// <summary>課文裡標出的本課單字：<c>start</c>（含）、<c>end</c>（不含）是句子內的字元位置，<c>word</c> 是單字表的條目。</summary>
public sealed record VocabularyMarkResponse(int Start, int End, string Word);

/// <summary>一個段落：切好的句子，與每句標出的本課單字（<c>Marks[i]</c> 對應 <c>Sentences[i]</c>，沒有單字資料時為空陣列）。</summary>
public sealed record LessonParagraphResponse(IReadOnlyList<string> Sentences, IReadOnlyList<IReadOnlyList<VocabularyMarkResponse>> Marks);

/// <summary>某個難度的課文：段落、每段切好的句子（速讀逐句亮起用）與字數。</summary>
public sealed record LessonLevelResponse(int Level, int WordCount, IReadOnlyList<LessonParagraphResponse> Paragraphs);

public sealed record VocabularyEntryResponse(string Word, string? Definition, string? Example);
public sealed record LessonVocabularyResponse(string Status, string? Error, IReadOnlyList<VocabularyEntryResponse> Entries);

public static class LessonEndpoints
{
    public static RouteGroupBuilder MapLessons(this RouteGroupBuilder api)
    {
        // 公開清單保留給同步與課程頁；個人資料只能從 /api/me 取得。
        api.MapGet("/lessons", async (string? q, string? difficulty, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            if (!ValidDifficulty(difficulty)) return Results.BadRequest(new ApiError("invalid-difficulty", "難度請選 Easier 或 Harder。"));
            var lessons = await Search(db.Lessons.AsNoTracking(), q, difficulty)
                .OrderByDescending(l => l.Date).ThenBy(l => l.Slug)
                .ToListAsync(ct);
            return Results.Ok(lessons.Select(l =>
                new LessonSummaryResponse(l.Id, l.Date, l.Slug, l.Title, l.Summary, l.Difficulty.ToString())));
        });

        var lesson = api.MapGroup("/lessons/{id:int}");

        // 單字取自主課程頁，所有難度共用；沒有資料仍回明確狀態與空清單。
        lesson.MapGet("/vocabulary", async (EnglishNewsDbContext db, int id, CancellationToken ct) =>
        {
            var found = await db.Lessons.AsNoTracking().Include(l => l.Vocabulary).SingleOrDefaultAsync(l => l.Id == id, ct);
            return found is null ? NotFound() : Results.Ok(new LessonVocabularyResponse(
                found.VocabularyStatus.ToString(), found.VocabularyError,
                found.Vocabulary.OrderBy(w => w.Position).Select(w => new VocabularyEntryResponse(w.Word, w.Definition, w.Example)).ToArray()));
        });

        // GET：課程頁標頭（標籤、日期、標題）、可切換的難度與課文狀態
        lesson.MapGet("/", async (EnglishNewsDbContext db, int id, CancellationToken ct) =>
        {
            var found = await db.Lessons.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, ct);
            return found is null ? NotFound() : Results.Ok(ToDetail(found));
        });

        // GET /levels/{level}：某個難度的課文。不屬於這一課的難度（例如 Easier 課的 Level 4）回 404；
        // 課文還沒有或解析失敗時回 409，原因在課程的 contentError。
        lesson.MapGet("/levels/{level:int}", async (EnglishNewsDbContext db, int id, int level, CancellationToken ct) =>
        {
            var found = await db.Lessons.AsNoTracking().Include(l => l.Levels).Include(l => l.Vocabulary).AsSplitQuery().SingleOrDefaultAsync(l => l.Id == id, ct);
            if (found is null) return NotFound();
            if (!LessonUrlScheme.LevelsOf(found.Difficulty).Contains(level))
            {
                return Results.NotFound(new ApiError("level_not_found", $"這一課是 {found.Difficulty} 課，沒有 Level {level}"));
            }
            if (found.ContentStatus != LessonContentStatus.Ready || found.Levels.SingleOrDefault(l => l.Level == level) is not { } text)
            {
                return Results.Conflict(found.ContentStatus == LessonContentStatus.Failed
                    ? new ApiError("content_failed", found.ContentError ?? "內容解析失敗")
                    : new ApiError("content_pending", "這一課的課文還沒有下載"));
            }
            // 本課單字（含詞形變化）在課文中標出來；規則見 VocabularyMatcher。單字表沒有資料時不標示。
            var matcher = new VocabularyMatcher(found.Vocabulary.OrderBy(w => w.Position).Select(w => w.Word));
            return Results.Ok(new LessonLevelResponse(
                text.Level,
                text.WordCount,
                [.. text.Paragraphs.Select(p =>
                {
                    var sentences = ReadingText.SplitSentences(p);
                    return new LessonParagraphResponse(
                        sentences,
                        [.. sentences.Select(s => (IReadOnlyList<VocabularyMarkResponse>)[.. matcher.Find(s).Select(m => new VocabularyMarkResponse(m.Start, m.End, m.Word))])]);
                })]));
        });

        // POST /reparse：用保存的原始 HTML 重新解析課文、單字與練習，不連原站（解析器修正後使用）。維護操作，只給管理員。
        lesson.MapPost("/reparse", async (EnglishNewsDbContext db, LessonContentLoader loader, VocabularyLoader vocabularyLoader,
            ExerciseLoader exerciseLoader, int id, CancellationToken ct) =>
        {
            var found = await db.Lessons.Include(l => l.Levels).Include(l => l.Vocabulary)
                .Include(l => l.Exercises).ThenInclude(e => e.Questions)
                .AsSplitQuery()
                .SingleOrDefaultAsync(l => l.Id == id, ct);
            if (found is null) return NotFound();
            await loader.LoadAsync(found, loader.SavedOnly, ct);
            await vocabularyLoader.LoadAsync(found, savedOnly: true, ct);
            await exerciseLoader.LoadAsync(found, savedOnly: true, ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDetail(found));
        }).RequireAdmin();

        return api;
    }

    private static IResult NotFound() => Results.NotFound(new ApiError("lesson_not_found", "找不到這一課"));

    private static LessonDetailResponse ToDetail(Lesson lesson) => new(
        lesson.Id,
        lesson.Date,
        lesson.Slug,
        lesson.Title,
        lesson.Summary,
        lesson.Difficulty.ToString(),
        LessonUrlScheme.LevelsOf(lesson.Difficulty),
        LessonUrlScheme.LevelOf(lesson.Difficulty, null),
        lesson.ContentStatus.ToString(),
        lesson.ContentError);

    private static bool ValidDifficulty(string? difficulty) => string.IsNullOrEmpty(difficulty) || difficulty is "Easier" or "Harder";

    private static IQueryable<Lesson> Search(IQueryable<Lesson> lessons, string? q, string? difficulty)
    {
        if (!string.IsNullOrWhiteSpace(q))
        {
            var keyword = q.Trim().ToLowerInvariant();
            // Contains 將 %、_ 視為一般文字，避免搜尋變成萬用字元比對。
            lessons = lessons.Where(l => l.Title.ToLower().Contains(keyword) || l.Summary.ToLower().Contains(keyword));
        }
        if (!string.IsNullOrEmpty(difficulty))
        {
            var category = Enum.Parse<Difficulty>(difficulty);
            lessons = lessons.Where(l => l.Difficulty == category);
        }
        return lessons;
    }

    public static RouteGroupBuilder MapPersonalLessons(this RouteGroupBuilder me)
    {
        me.MapLessonDashboard();
        me.MapGet("/lessons", async (string? q, string? difficulty, bool? unfinished, bool? favorites,
            HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            if (!ValidDifficulty(difficulty)) return Results.BadRequest(new ApiError("invalid-difficulty", "難度請選 Easier 或 Harder。"));
            var memberId = http.CurrentMemberId();
            var query = Search(db.Lessons.AsNoTracking(), q, difficulty);
            if (favorites == true)
                query = query.Where(l => db.LessonFavorites.Any(f => f.MemberId == memberId && f.LessonId == l.Id));
            // 進度依練習完成度：可對答案的練習中，這位成員至少交過一次作答的比例
            if (unfinished == true)
                query = query.Where(l =>
                    db.Exercises.Count(e => e.LessonId == l.Id && e.HasAnswers) == 0
                    || db.Exercises.Count(e => e.LessonId == l.Id && e.HasAnswers && db.ExerciseAttempts.Any(a => a.MemberId == memberId && a.ExerciseId == e.Id))
                        < db.Exercises.Count(e => e.LessonId == l.Id && e.HasAnswers));
            var rows = await query.OrderByDescending(l => l.Date).ThenBy(l => l.Slug)
                .Select(l => new
                {
                    Lesson = l,
                    Favorite = db.LessonFavorites.Any(f => f.MemberId == memberId && f.LessonId == l.Id),
                    Total = db.Exercises.Count(e => e.LessonId == l.Id && e.HasAnswers),
                    Completed = db.Exercises.Count(e => e.LessonId == l.Id && e.HasAnswers && db.ExerciseAttempts.Any(a => a.MemberId == memberId && a.ExerciseId == e.Id)),
                }).ToListAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(rows.Select(r => new PersonalLessonResponse(r.Lesson.Id, r.Lesson.Date, r.Lesson.Slug,
                r.Lesson.Title, r.Lesson.Summary, r.Lesson.Difficulty.ToString(), r.Favorite, LessonProgress.Percent(r.Completed, r.Total),
                r.Lesson.ImageLocalPath is null ? null : $"/api/lessons/{r.Lesson.Id}/image")));
        });

        me.MapPut("/lessons/{id:int}/favorite", async (int id, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            if (!await db.Lessons.AnyAsync(l => l.Id == id, ct)) return Results.NotFound();
            var memberId = http.CurrentMemberId();
            // 複合主鍵與 ON CONFLICT 讓重送及多個裝置同時操作保持冪等。
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO LessonFavorites (MemberId, LessonId) VALUES ({memberId}, {id}) ON CONFLICT DO NOTHING", ct);
            return Results.NoContent();
        });
        me.MapDelete("/lessons/{id:int}/favorite", async (int id, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            if (!await db.Lessons.AnyAsync(l => l.Id == id, ct)) return Results.NotFound();
            var memberId = http.CurrentMemberId();
            await db.LessonFavorites.Where(f => f.MemberId == memberId && f.LessonId == id).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });
        return me;
    }
}
