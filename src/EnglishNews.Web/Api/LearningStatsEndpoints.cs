using EnglishNews.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

public sealed record LearningStatsResponse(int StreakDays, double? OverallAccuracy, double? RecentAccuracy,
    int CompletedLessons, string TimeZone, DateOnly Today, int WeeklyActiveMinutes = 0,
    IReadOnlyList<LearningDay>? Calendar = null, IReadOnlyList<PracticeAccuracy>? Practices = null,
    IReadOnlyList<CompletedLesson>? WeeklyLessons = null);
public sealed record LearningDay(DateOnly Date, int Count);
public sealed record PracticeAccuracy(string Kind, double? Accuracy);
public sealed record CompletedLesson(int Id, string Title, string Difficulty, DateOnly CompletedAt);

public static class LearningStatsEndpoints
{
    public static RouteGroupBuilder MapLearningStats(this RouteGroupBuilder me)
    {
        me.MapGet("/stats", async (HttpContext http, EnglishNewsDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var memberId = http.CurrentMemberId();
            var now = time.GetUtcNow();
            var zone = time.LocalTimeZone;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            var reviews = await db.LearningReviews.AsNoTracking()
                .Where(r => r.MemberId == memberId && r.ReviewedAt <= now.UtcDateTime).ToListAsync(ct);
            DateOnly Day(LearningReview r) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(r.ReviewedAt, zone));
            var days = reviews.Select(Day).ToHashSet();
            var cursor = days.Contains(today) ? today : today.AddDays(-1);
            var streak = 0;
            while (days.Contains(cursor)) { streak++; cursor = cursor.AddDays(-1); }
            static double? Accuracy(IEnumerable<LearningReview> rows)
            {
                var total = rows.Sum(r => (long)r.QuestionCount);
                return total == 0 ? null : Math.Round(100d * rows.Sum(r => (long)r.CorrectCount) / total, 1);
            }
            var completed = await db.Lessons.CountAsync(l =>
                db.Exercises.Any(e => e.LessonId == l.Id && e.HasAnswers) &&
                !db.Exercises.Any(e => e.LessonId == l.Id && e.HasAnswers &&
                    !db.ExerciseAttempts.Any(a => a.MemberId == memberId && a.ExerciseId == e.Id)), ct);
            var weekStart = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
            var weekly = reviews.Where(r => Day(r) >= weekStart).ToList();
            var minutes = weekly.Select(r => r.ReviewedAt.Ticks / TimeSpan.TicksPerMinute).Distinct().Count();
            var calendar = Enumerable.Range(0, 84).Select(i => today.AddDays(i - 83))
                .Select(d => new LearningDay(d, reviews.Count(r => Day(r) == d))).ToList();
            var attempts = await (from a in db.ExerciseAttempts.AsNoTracking()
                                  join e in db.Exercises on a.ExerciseId equals e.Id
                                  where a.MemberId == memberId && a.SubmittedAt <= now.UtcDateTime
                                  select new { a.ExerciseId, a.SubmittedAt, a.CorrectCount, a.QuestionCount, e.Kind, e.LessonId }).ToListAsync(ct);
            DateOnly AttemptDay(DateTime at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(at, zone));
            var weekAttempts = attempts.Where(a => AttemptDay(a.SubmittedAt) >= weekStart).ToList();
            var weekExerciseIds = weekAttempts.Select(a => a.ExerciseId).Distinct().ToArray();
            // 舊作答只保存總題數；與舊統計回填相同，以目前可批改題數限制分母。
            var questions = await db.ExerciseQuestions.AsNoTracking().Where(q => weekExerciseIds.Contains(q.ExerciseId))
                .Select(q => new { q.ExerciseId, q.Answers }).ToListAsync(ct);
            var gradable = questions.GroupBy(q => q.ExerciseId).ToDictionary(g => g.Key, g => g.Count(q => q.Answers.Count > 0));
            int Total(int id, int count, int correct) => Math.Max(correct, Math.Min(count, gradable.GetValueOrDefault(id)));
            var practices = weekAttempts.GroupBy(a => a.Kind)
                .Select(g => new PracticeAccuracy(EnglishNews.Core.Exercises.ExerciseKinds.Name(g.Key), g.Sum(a => (long)Total(a.ExerciseId, a.QuestionCount, a.CorrectCount)) is var total && total > 0
                    ? Math.Round(100d * g.Sum(a => (long)a.CorrectCount) / total, 1) : null)).ToList();
            var lessons = await db.Lessons.AsNoTracking().ToListAsync(ct);
            var exercises = await db.Exercises.AsNoTracking().Where(e => e.HasAnswers).Select(e => new { e.Id, e.LessonId }).ToListAsync(ct);
            var weeklyLessons = new List<CompletedLesson>();
            foreach (var l in lessons)
            {
                var required = exercises.Where(e => e.LessonId == l.Id).Select(e => e.Id).ToList();
                var first = attempts.Where(a => required.Contains(a.ExerciseId)).GroupBy(a => a.ExerciseId)
                    .Select(g => g.Min(a => a.SubmittedAt)).ToList();
                if (required.Count == 0 || first.Count != required.Count) continue;
                var day = AttemptDay(first.Max());
                if (day >= weekStart) weeklyLessons.Add(new(l.Id, l.Title, l.Difficulty.ToString(), day));
            }
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new LearningStatsResponse(streak, Accuracy(reviews),
                Accuracy(reviews.Where(r => Day(r) >= today.AddDays(-6))), completed, zone.Id, today,
                minutes, calendar, practices, weeklyLessons));
        });
        return me;
    }
}
