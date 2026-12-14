using EnglishNews.Core.Data;
using EnglishNews.Core.Reviewing;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

public sealed record ReadingPositionRequest(int Level, int Paragraph);
public sealed record ContinueLessonResponse(int Id, string Title, int Level, int Paragraph, int Progress, string? ImageUrl);
public sealed record LessonDashboardResponse(DateOnly Today, int NewLessonCount, ContinueLessonResponse? ContinueLesson,
    int DueFlashcards, int Mistakes, int WeeklyReadLessons, int WeeklyStudyDays, int WeeklyQuestions, double? WeeklyAccuracy);

public static class LessonDashboardEndpoints
{
    public static void MapLessonDashboard(this RouteGroupBuilder me)
    {
        me.MapPut("/lessons/{id:int}/reading-position", async (int id, ReadingPositionRequest request,
            HttpContext http, EnglishNewsDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var lesson = await db.Lessons.AsNoTracking().Include(l => l.Levels).SingleOrDefaultAsync(l => l.Id == id, ct);
            if (lesson is null) return Results.NotFound(new ApiError("lesson_not_found", "找不到這一課"));
            var level = lesson.Levels.SingleOrDefault(l => l.Level == request.Level);
            if (level is null || request.Paragraph < 1 || request.Paragraph > level.Paragraphs.Count)
                return Results.BadRequest(new ApiError("invalid-reading-position", "請指定這一課有效的難度與段落。"));
            var memberId = http.CurrentMemberId();
            var now = time.GetUtcNow().UtcDateTime;
            // 原子 upsert：不同分頁首次寫入也不會因複合主鍵碰撞而失敗。
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO LessonReadingPositions (MemberId, LessonId, Level, Paragraph, UpdatedAt) VALUES ({memberId}, {id}, {request.Level}, {request.Paragraph}, {now}) ON CONFLICT(MemberId, LessonId) DO UPDATE SET Level = excluded.Level, Paragraph = excluded.Paragraph, UpdatedAt = excluded.UpdatedAt", ct);
            return Results.NoContent();
        }).RequireMember();

        me.MapGet("/lessons/dashboard", async (HttpContext http, EnglishNewsDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var memberId = http.CurrentMemberId();
            var now = time.GetUtcNow().UtcDateTime;
            var zone = time.LocalTimeZone;
            var localNow = TimeZoneInfo.ConvertTimeFromUtc(now, zone);
            var today = DateOnly.FromDateTime(localNow);
            var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
            var weekStart = TimeZoneInfo.ConvertTimeToUtc(monday.ToDateTime(TimeOnly.MinValue), zone);
            var endOfToday = FlashcardScheduler.EndOfToday(now, zone);
            var position = await db.LessonReadingPositions.AsNoTracking().Where(p => p.MemberId == memberId)
                .OrderByDescending(p => p.UpdatedAt).ThenByDescending(p => p.LessonId).FirstOrDefaultAsync(ct);
            ContinueLessonResponse? resume = null;
            if (position is not null)
            {
                var lesson = await db.Lessons.AsNoTracking().SingleAsync(l => l.Id == position.LessonId, ct);
                var total = await db.Exercises.CountAsync(e => e.LessonId == lesson.Id && e.HasAnswers, ct);
                var completed = await db.Exercises.CountAsync(e => e.LessonId == lesson.Id && e.HasAnswers && db.ExerciseAttempts.Any(a => a.MemberId == memberId && a.ExerciseId == e.Id), ct);
                resume = new(lesson.Id, lesson.Title, position.Level, position.Paragraph, LessonProgress.Percent(completed, total),
                    lesson.ImageLocalPath is null ? null : $"/api/lessons/{lesson.Id}/image");
            }
            var readings = await db.LessonReadingPositions.AsNoTracking()
                .Where(p => p.MemberId == memberId && p.UpdatedAt >= weekStart && p.UpdatedAt <= now).ToListAsync(ct);
            var reviews = await db.LearningReviews.AsNoTracking()
                .Where(r => r.MemberId == memberId && r.ReviewedAt >= weekStart && r.ReviewedAt <= now).ToListAsync(ct);
            var days = reviews.Select(r => r.ReviewedAt)
                .Select(d => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(d, zone))).Distinct().Count();
            var questions = reviews.Sum(r => r.QuestionCount);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new LessonDashboardResponse(today, await db.Lessons.CountAsync(l => l.Date == today, ct), resume,
                await db.Flashcards.CountAsync(c => c.MemberId == memberId && c.DueAt < endOfToday, ct),
                await db.ExerciseMistakes.CountAsync(m => m.MemberId == memberId, ct), readings.Count, days, questions,
                questions == 0 ? null : Math.Round(100d * reviews.Sum(r => r.CorrectCount) / questions, 1)));
        }).RequireMember();
    }
}
