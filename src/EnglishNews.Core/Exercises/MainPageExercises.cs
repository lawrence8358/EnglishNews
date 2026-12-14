using EnglishNews.Core.Data;
using EnglishNews.Core.Parsing;
using EnglishNews.Core.Source;

namespace EnglishNews.Core.Exercises;

/// <summary>
/// 主課程頁上的練習（單字／同義字／片語配對、是非題、閱讀選擇題、聽力選擇題、聽力填空）：
/// 題目取自已保存的主課程頁，答案取自本機保存的 PDF（<c>slug.pdf</c>，只用來解析、不對外提供）或由課文推出。
/// 對應不到答案的題目標記「此題沒有答案」，原因寫在練習的 <see cref="Exercise.AnswerProblem"/> 並回報給同步紀錄。
/// </summary>
internal static class MainPageExercises
{
    /// <summary>
    /// 解析並寫入主課程頁的練習。回傳值是讓這一課下次同步要重試的失敗（主課程頁或 PDF 取不到）；
    /// 對應不到答案（原站內容本身的問題，重試也不會變）放進 <paramref name="warnings"/>。
    /// </summary>
    public static async Task<string?> LoadAsync(SourceFetcher fetcher, Lesson lesson, bool savedOnly, ICollection<string> warnings, CancellationToken ct)
    {
        var html = savedOnly
            ? await fetcher.GetSavedPageAsync(lesson.SourcePath, ct)
            : await fetcher.GetPageAsync(lesson.SourcePath, ct);
        // 重新解析時沒有保存的主課程頁：保留既有的練習不動
        if (html is null) return null;

        // 主課程頁沒有答案在 PDF 的練習時，不必下載 PDF
        var needsPdf = MainPageExerciseParser.Parse(html, pdfAnswers: null).Any(e => e.AnswerSource == MainPageExerciseParser.PdfSource);
        string? problem = null;
        string? pdfAnswers = null;
        if (needsPdf)
        {
            try
            {
                var pdfPath = Path.ChangeExtension(lesson.SourcePath, ".pdf").Replace('\\', '/');
                pdfAnswers = MainPageExerciseParser.ReadPdfAnswers(await fetcher.GetFileAsync(pdfPath, savedOnly, ct));
            }
            catch (SourceFetchException ex)
            {
                problem = $"PDF（{ex.Url}）{ex.Reason}";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // PDF 壞掉（讀不出文字）：和找不到答案一樣，重試也不會變
                warnings.Add($"PDF 無法讀取：{ex.Message}");
                pdfAnswers = string.Empty;
            }
        }

        var parsed = MainPageExerciseParser.Parse(html, pdfAnswers);
        lesson.Exercises.RemoveAll(e => ExerciseKinds.MainPage.Contains(e.Kind) && parsed.All(p => p.Kind != e.Kind));
        foreach (var exercise in parsed)
        {
            Apply(lesson, exercise);
            // 取不到 PDF 的原因已經在 problem 裡（下次同步重試），不重複記
            if (problem is null) foreach (var reason in exercise.Problems) warnings.Add(reason);
        }
        return problem;
    }

    private static void Apply(Lesson lesson, MainPageExercise parsed)
    {
        var exercise = lesson.Exercises.SingleOrDefault(e => e.Kind == parsed.Kind);
        if (exercise is null)
        {
            exercise = new Exercise { Kind = parsed.Kind, SourcePath = lesson.SourcePath };
            lesson.Exercises.Add(exercise);
        }
        exercise.SourcePath = lesson.SourcePath;
        exercise.WordBank = [.. parsed.Bank];
        exercise.Ending = parsed.Ending;
        exercise.HasAnswers = parsed.Questions.Any(q => q.Answers.Count > 0);
        var reason = string.Join("；", parsed.Problems);
        exercise.AnswerProblem = parsed.Problems.Count == 0 ? null : reason[..Math.Min(reason.Length, 1000)];

        exercise.Questions.RemoveAll(q => q.Position >= parsed.Questions.Count);
        foreach (var q in parsed.Questions)
        {
            var question = exercise.Questions.SingleOrDefault(x => x.Position == q.Position);
            if (question is null)
            {
                question = new ExerciseQuestion { Position = q.Position };
                exercise.Questions.Add(question);
            }
            question.Prompt = q.Prompt;
            question.Hint = null;
            question.Options = [.. q.Options];
            question.Answers = [.. q.Answers];
        }
    }
}
