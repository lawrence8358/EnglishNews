using EnglishNews.Core.Data;
using EnglishNews.Core.Exercises;
using EnglishNews.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnglishNews.Web.Api;

/// <summary>一題的題目（不含答案）。</summary>
/// <param name="Prompt">填空題是這一格之前的課文，段落換行以 <c>\n</c> 表示。</param>
/// <param name="Hint">提示（動詞時態填空是要變化的原形動詞）。</param>
/// <param name="Options">選項：選詞的候選字，或選擇題、是非題這一題的選項（作答時送出選中的選項文字）；自由填空為空。</param>
/// <param name="After">空格之後的文字（聽音拼字一行裡空格後面的部分），沒有時為空字串。</param>
/// <param name="AudioUrl">這一題的單句音檔（聽寫）：本站提供的位址，不是原站；沒有或還沒下載時為 null。</param>
/// <param name="Suffix">固定接在作答後面的文字（重組句子的句尾標點），其他題型為空字串。重組句子的 <paramref name="Options"/> 是要排列的字詞（打亂的順序）。</param>
public sealed record ExerciseQuestionResponse(int Position, string Prompt, string? Hint, IReadOnlyList<string> Options, string After = "", string? AudioUrl = null, string Suffix = "");

/// <summary>一種練習的題目（不含答案）。</summary>
/// <param name="Kind">練習種類，例如 <c>verb-tense</c>。</param>
/// <param name="HasAnswers">false 時整個練習「此題沒有答案」，不能對答案。</param>
/// <param name="WordBank">字庫；配對題是右欄的選項（依原站 a、b、c… 順序），作答時送出選中的選項文字。</param>
/// <param name="AudioUrl">整個練習共用的音檔（聽音拼字）：本站提供的位址；沒有或還沒下載時為 null。</param>
/// <param name="AnswerProblem">有題目對應不到答案時的原因（例如 PDF 找不到答案）；全部都有答案時為 null。</param>
public sealed record ExerciseResponse(
    int Id,
    string Kind,
    bool HasAnswers,
    IReadOnlyList<string> WordBank,
    IReadOnlyList<ExerciseQuestionResponse> Questions,
    string Ending,
    string? AudioUrl = null,
    string? AnswerProblem = null);

/// <summary>一課的練習。</summary>
/// <param name="Status"><c>Pending</c>（還沒抓）、<c>Ready</c> 或 <c>Failed</c>（原因在 <paramref name="Error"/>）。</param>
public sealed record LessonExercisesResponse(string Status, string? Error, IReadOnlyList<ExerciseResponse> Exercises);

public sealed record SubmitAttemptRequest(IReadOnlyList<string?>? Responses);

/// <summary>一題的批改結果。<paramref name="Correct"/> 為 null 表示此題沒有答案。</summary>
/// <param name="Marks">整句作答（聽寫、去掉字母還原）的逐字標示，依作答的順序；其他題型為 null。</param>
public sealed record QuestionResultResponse(int Position, string Response, bool? Correct, IReadOnlyList<string> Answers, IReadOnlyList<WordMarkResponse>? Marks = null);

/// <summary>逐字標示：<paramref name="Status"/> 是 <c>correct</c>、<c>wrong</c>（<paramref name="Expected"/> 是該有的字）、<c>missing</c>（漏寫，<paramref name="Text"/> 為空）或 <c>extra</c>（多寫）。</summary>
public sealed record WordMarkResponse(string Status, string Text, string? Expected);

/// <summary>提示：第 <paramref name="Level"/> 級（共 <paramref name="MaxLevel"/> 級），每個字露出前 N 個字母。</summary>
public sealed record HintResponse(int Level, int MaxLevel, string Text);

/// <summary>一次作答的批改結果（提交後，或之後回來看最近一次）。</summary>
public sealed record AttemptResponse(
    int ExerciseId,
    DateTime SubmittedAt,
    int CorrectCount,
    int QuestionCount,
    IReadOnlyList<QuestionResultResponse> Results);

/// <summary>某位成員在一課各練習最近一次的作答（沒做過的練習不列出）。</summary>
public sealed record LessonAttemptsResponse(IReadOnlyList<AttemptResponse> Attempts);

/// <summary>成員的一筆錯題。</summary>
public sealed record MistakeResponse(
    int QuestionId,
    int LessonId,
    string LessonTitle,
    int ExerciseId,
    string Kind,
    int Position,
    string Prompt,
    string? Hint,
    string LastResponse,
    IReadOnlyList<string> Answers,
    int WrongCount,
    DateTime LastWrongAt,
    int ConsecutiveCorrect);

/// <summary>
/// 練習題：題目全家共用、不含答案（<c>/api/lessons/{id}/exercises</c>）；
/// 提交作答、最近一次結果、錯題依成員保存（<c>/api/me</c>）。答案只在批改後回傳。
/// </summary>
public static class ExerciseEndpoints
{
    private static readonly ApiError NoAnswers = new("no_answers", "此題沒有答案：原站頁面沒有提供這個練習的答案，暫時不能對答案。");

    public static RouteGroupBuilder MapExercises(this RouteGroupBuilder api)
    {
        api.MapGet("/lessons/{id:int}/exercises", async (int id, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var lesson = await db.Lessons.AsNoTracking()
                .Include(l => l.Exercises).ThenInclude(e => e.Questions)
                .AsSplitQuery()
                .SingleOrDefaultAsync(l => l.Id == id, ct);
            if (lesson is null) return Results.NotFound(new ApiError("lesson_not_found", "找不到這一課"));
            return Results.Ok(new LessonExercisesResponse(
                lesson.ExerciseStatus.ToString(),
                lesson.ExerciseError,
                [.. lesson.Exercises.OrderBy(e => e.Kind).Select(e => new ExerciseResponse(
                    e.Id,
                    ExerciseKinds.Name(e.Kind),
                    e.HasAnswers,
                    e.WordBank,
                    [.. e.Questions.OrderBy(q => q.Position).Select(q => new ExerciseQuestionResponse(
                        q.Position, q.Prompt, q.Hint, q.Options, q.After,
                        q.AudioPath is null ? null : $"/api/exercises/{e.Id}/questions/{q.Position}/audio",
                        q.Suffix))],
                    e.Ending,
                    e.AudioPath is null ? null : $"/api/exercises/{e.Id}/audio",
                    e.AnswerProblem))]));
        });

        // 練習的音檔：聽音拼字的整段音檔、聽寫每一句的單句音檔。檔案在同步時下載到本機，支援 Range（重播、拖曳）
        api.MapGet("/exercises/{exerciseId:int}/audio", async (int exerciseId, EnglishNewsDbContext db, IOptions<EnglishNewsOptions> options, CancellationToken ct) =>
        {
            var exercise = await db.Exercises.AsNoTracking().SingleOrDefaultAsync(e => e.Id == exerciseId, ct);
            if (exercise is null) return Results.NotFound(new ApiError("exercise_not_found", "找不到這個練習"));
            return exercise.AudioPath is null
                ? Results.NotFound(new ApiError("audio_not_found", "這個練習沒有音檔，或音檔還沒下載。"))
                : LessonMediaEndpoints.MediaFile(options.Value, exercise.AudioPath, "audio/mpeg");
        });
        api.MapGet("/exercises/{exerciseId:int}/questions/{position:int}/audio", async (int exerciseId, int position, EnglishNewsDbContext db, IOptions<EnglishNewsOptions> options, CancellationToken ct) =>
        {
            var question = await db.ExerciseQuestions.AsNoTracking().SingleOrDefaultAsync(q => q.ExerciseId == exerciseId && q.Position == position, ct);
            if (question is null) return Results.NotFound(new ApiError("question_not_found", "找不到這一題"));
            return question.AudioPath is null
                ? Results.NotFound(new ApiError("audio_not_found", "這一題沒有音檔，或音檔還沒下載。"))
                : LessonMediaEndpoints.MediaFile(options.Value, question.AudioPath, "audio/mpeg");
        });

        // 提示：整句作答與拼字的題目（聽寫、去掉字母還原、聽音拼字）可以要提示，第 N 級每個字露出前 N 個字母。
        // 題目 API 不含答案，所以提示由這裡依級數產生；沒有答案的題目沒有提示。
        api.MapGet("/exercises/{exerciseId:int}/questions/{position:int}/hint", async (int exerciseId, int position, int? level, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var exercise = await db.Exercises.AsNoTracking().Include(e => e.Questions).SingleOrDefaultAsync(e => e.Id == exerciseId, ct);
            if (exercise is null) return Results.NotFound(new ApiError("exercise_not_found", "找不到這個練習"));
            // 動詞時態填空與主課程頁的練習（配對、選擇、聽力填空）沒有提示：提示會直接露出選項或答案
            if (exercise.Kind == ExerciseKind.VerbTense || ExerciseKinds.MainPage.Contains(exercise.Kind)) return Results.NotFound(new ApiError("hint_not_available", "這種練習沒有提示。"));
            var question = exercise.Questions.SingleOrDefault(q => q.Position == position);
            if (question is null) return Results.NotFound(new ApiError("question_not_found", "找不到這一題"));
            if (question.Answers.Count == 0) return Results.Conflict(NoAnswers);
            var hint = SentenceText.Hint(question.Answers[0], level ?? 1);
            return Results.Ok(new HintResponse(hint.Level, hint.MaxLevel, hint.Text));
        });
        return api;
    }

    public static RouteGroupBuilder MapPersonalExercises(this RouteGroupBuilder me)
    {
        me.MapMistakePractice();
        // 這一課各練習最近一次的作答（離開再回來看得到上次結果）
        me.MapGet("/lessons/{id:int}/exercises", async (int id, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            if (!await db.Lessons.AnyAsync(l => l.Id == id, ct)) return Results.NotFound(new ApiError("lesson_not_found", "找不到這一課"));
            var memberId = http.CurrentMemberId();
            var exercises = await db.Exercises.AsNoTracking().Include(e => e.Questions)
                .Where(e => e.LessonId == id).ToListAsync(ct);
            var ids = exercises.Select(e => e.Id).ToList();
            var latest = await db.ExerciseAttempts.AsNoTracking()
                .Where(a => a.MemberId == memberId && ids.Contains(a.ExerciseId))
                .GroupBy(a => a.ExerciseId)
                .Select(g => g.OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id).First())
                .ToListAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new LessonAttemptsResponse(
                [.. latest.Select(a => ToResponse(exercises.Single(e => e.Id == a.ExerciseId), a, Grade(exercises.Single(e => e.Id == a.ExerciseId), a.Responses)))]));
        });

        // 提交作答：批改後保存作答紀錄，答錯的題目自動成為這位成員的錯題
        me.MapPost("/exercises/{exerciseId:int}/attempts", async (int exerciseId, SubmitAttemptRequest request,
            HttpContext http, EnglishNewsDbContext db, TimeProvider time, ILearningActivityRecorder activity, CancellationToken ct) =>
        {
            var exercise = await db.Exercises.AsNoTracking().Include(e => e.Questions)
                .SingleOrDefaultAsync(e => e.Id == exerciseId, ct);
            if (exercise is null) return Results.NotFound(new ApiError("exercise_not_found", "找不到這個練習"));
            if (!exercise.HasAnswers) return Results.Conflict(NoAnswers);

            var responses = (request.Responses ?? []).Select(r => r ?? string.Empty).ToList();
            if (responses.Count != exercise.Questions.Count)
            {
                return Results.BadRequest(new ApiError("invalid_responses", $"這個練習有 {exercise.Questions.Count} 題，請每一題都送出作答（沒作答送空字串）。"));
            }
            if (responses.Any(r => r.Length > ExerciseRules.ResponseMaxLength))
            {
                return Results.BadRequest(new ApiError("response_too_long", $"每一題的作答最多 {ExerciseRules.ResponseMaxLength} 個字。"));
            }

            var memberId = http.CurrentMemberId();
            var now = time.GetUtcNow().UtcDateTime;
            var verdicts = Grade(exercise, responses);
            var attempt = new ExerciseAttempt
            {
                MemberId = memberId,
                ExerciseId = exercise.Id,
                SubmittedAt = now,
                Responses = responses,
                CorrectCount = verdicts.Count(v => v.Correct == true),
                QuestionCount = verdicts.Count,
            };
            db.ExerciseAttempts.Add(attempt);

            // 錯題：答錯（沒有答案的題目不算）的題目新增或累加；同一題只有一筆
            var questionIds = exercise.Questions.ToDictionary(q => q.Position, q => q.Id);
            var wrongIds = verdicts.Where(v => v.Correct == false).Select(v => questionIds[v.Position]).ToList();
            var existing = await db.ExerciseMistakes
                .Where(m => m.MemberId == memberId && wrongIds.Contains(m.QuestionId))
                .ToDictionaryAsync(m => m.QuestionId, ct);
            foreach (var verdict in verdicts.Where(v => v.Correct == false))
            {
                var questionId = questionIds[verdict.Position];
                if (!existing.TryGetValue(questionId, out var mistake))
                {
                    mistake = new ExerciseMistake { MemberId = memberId, QuestionId = questionId, FirstWrongAt = now };
                    db.ExerciseMistakes.Add(mistake);
                }
                mistake.LastResponse = verdict.Response;
                mistake.WrongCount++;
                mistake.ConsecutiveCorrect = 0;
                mistake.LastWrongAt = now;
            }
            await activity.RecordAsync(memberId, "exercise", attempt.CorrectCount, verdicts.Count(v => v.Correct is not null), ct);
            return Results.Ok(ToResponse(exercise, attempt, verdicts));
        });

        // 錯題：答錯的題目（最近答錯的在前），含正確答案
        me.MapGet("/mistakes", async (int? lessonId, string? kind, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var memberId = http.CurrentMemberId();
            var rows = await (
                from m in db.ExerciseMistakes.AsNoTracking()
                where m.MemberId == memberId
                join q in db.ExerciseQuestions on m.QuestionId equals q.Id
                join e in db.Exercises on q.ExerciseId equals e.Id
                join l in db.Lessons on e.LessonId equals l.Id
                orderby m.LastWrongAt descending, q.Position
                select new { m, q, e.Kind, e.Id, LessonId = l.Id, l.Title }).ToListAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(rows.Where(r => (!lessonId.HasValue || r.LessonId == lessonId) && (string.IsNullOrEmpty(kind) || ExerciseKinds.Name(r.Kind) == kind)).Select(r => new MistakeResponse(
                r.q.Id, r.LessonId, r.Title, r.Id, ExerciseKinds.Name(r.Kind), r.q.Position, r.q.Prompt, r.q.Hint,
                r.m.LastResponse, r.q.Answers, r.m.WrongCount, r.m.LastWrongAt, r.m.ConsecutiveCorrect)));
        });
        return me;
    }

    private static List<QuestionVerdict> Grade(Exercise exercise, IReadOnlyList<string> responses) =>
        [.. exercise.Questions.OrderBy(q => q.Position).Select((q, i) =>
            AnswerChecker.Check(exercise.Kind, q.Position, q.Answers, i < responses.Count ? responses[i] : string.Empty))];

    private static AttemptResponse ToResponse(Exercise exercise, ExerciseAttempt attempt, IReadOnlyList<QuestionVerdict> verdicts) => new(
        exercise.Id,
        attempt.SubmittedAt,
        attempt.CorrectCount,
        attempt.QuestionCount,
        [.. verdicts.Select(v => new QuestionResultResponse(
            v.Position, v.Response, v.Correct, v.Answers,
            v.Marks is null ? null : [.. v.Marks.Select(m => new WordMarkResponse(m.Status, m.Text, m.Expected))]))]);
}
