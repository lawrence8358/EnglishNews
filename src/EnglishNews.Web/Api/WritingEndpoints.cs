using System.Text.Json;
using EnglishNews.Core.Data;
using EnglishNews.Core.Exercises;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

public sealed record SaveWritingRequest(string? Note, Dictionary<int, string?>? Answers);
public sealed record WritingQuestion(int Id, int Position, string Prompt);
public sealed record WritingResponse(string Note, Dictionary<int, string> Answers, DateTime? UpdatedAt, IReadOnlyList<WritingQuestion> Questions);

public static class WritingEndpoints
{
    public static RouteGroupBuilder MapPersonalWriting(this RouteGroupBuilder me)
    {
        // 繼承 /api/me 的成員授權；只列出目前成員曾儲存且有內容的筆記。
        me.MapGet("/writing", async (HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var rows = await (from w in db.LessonWritings.AsNoTracking()
                              join l in db.Lessons on w.LessonId equals l.Id
                              where w.MemberId == http.CurrentMemberId()
                              orderby w.UpdatedAt descending
                              select new { Writing = w, l.Title }).ToListAsync(ct);
            var result = new List<object>();
            foreach (var row in rows)
            {
                var questions = await Questions(db, row.Writing.LessonId, ct);
                if (!string.IsNullOrWhiteSpace(row.Writing.Note))
                    result.Add(new { row.Writing.LessonId, LessonTitle = row.Title, QuestionId = (int?)null,
                        Prompt = "課程筆記", Text = row.Writing.Note, row.Writing.UpdatedAt });
                foreach (var (id, text) in ReadAnswers(row.Writing).Where(a => !string.IsNullOrWhiteSpace(a.Value)))
                {
                    var question = questions.FirstOrDefault(q => q.Id == id);
                    if (question is null) continue;
                    result.Add(new { row.Writing.LessonId, LessonTitle = row.Title, QuestionId = (int?)id,
                        Prompt = question.Prompt, Text = text, row.Writing.UpdatedAt });
                }
            }
            return Results.Ok(result);
        });
        me.MapGet("/lessons/{id:int}/writing", async (int id, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!await db.Lessons.AnyAsync(l => l.Id == id, ct)) return Results.NotFound();
            var questions = await Questions(db, id, ct);
            var writing = await db.LessonWritings.FindAsync([http.CurrentMemberId(), id], ct);
            return Results.Ok(new WritingResponse(writing?.Note ?? "", ReadAnswers(writing), writing?.UpdatedAt, questions));
        });
        me.MapPut("/lessons/{id:int}/writing", async (int id, SaveWritingRequest request, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (request.Note is null || request.Note.Length > 10000 || request.Answers is null ||
                request.Answers.Count > 100 || request.Answers.Values.Any(a => a is null || a.Length > 10000))
                return Results.BadRequest(new ApiError("invalid-writing", "筆記與每題回答最多 10,000 字，請縮短後再儲存。"));
            if (!await db.Lessons.AnyAsync(l => l.Id == id, ct)) return Results.NotFound();
            var questions = await Questions(db, id, ct);
            if (request.Answers.Keys.Except(questions.Select(q => q.Id)).Any())
                return Results.BadRequest(new ApiError("invalid-question", "討論題已更新，請重新載入課程後再試。"));
            var memberId = http.CurrentMemberId();
            var writing = await db.LessonWritings.FindAsync([memberId, id], ct);
            if (writing is null)
            {
                writing = new LessonWriting { MemberId = memberId, LessonId = id };
                db.LessonWritings.Add(writing);
            }
            writing.Note = request.Note;
            writing.AnswersJson = JsonSerializer.Serialize(request.Answers);
            writing.UpdatedAt = DateTime.UtcNow;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // 兩個裝置首次儲存同一份筆記時，複合主鍵保護資料；讓使用者保留草稿重試。
                db.ChangeTracker.Clear();
                if (await db.LessonWritings.AnyAsync(w => w.MemberId == memberId && w.LessonId == id, ct))
                    return Results.Conflict(new ApiError("writing-conflict", "另一個視窗剛儲存了筆記。你的修改仍在畫面上，請確認後再按儲存。"));
                throw;
            }
            return Results.Ok(new WritingResponse(writing.Note, ReadAnswers(writing), writing.UpdatedAt, questions));
        });
        return me;
    }

    private static Dictionary<int, string> ReadAnswers(LessonWriting? writing) =>
        writing is null ? [] : JsonSerializer.Deserialize<Dictionary<int, string>>(writing.AnswersJson)!;

    private static async Task<List<WritingQuestion>> Questions(EnglishNewsDbContext db, int lessonId, CancellationToken ct)
    {
        var questions = await db.Exercises.AsNoTracking().Where(e => e.LessonId == lessonId && e.Kind == ExerciseKind.DiscussionQuestions)
            .SelectMany(e => e.Questions).OrderBy(q => q.Position).ToListAsync(ct);
        // 自由寫作需要可閱讀的問句；這裡的 Prompt 是討論引導，不參與重組問句批改。
        return questions.Select(q => new WritingQuestion(q.Id, q.Position, q.Answers.FirstOrDefault() ?? q.Prompt)).ToList();
    }
}
