using System.Net;
using EnglishNews.Core.Data;
using EnglishNews.Core.Lessons;
using EnglishNews.Core.Media;
using EnglishNews.Core.Parsing;
using EnglishNews.Core.Source;

namespace EnglishNews.Core.Exercises;

/// <summary>
/// 一課的練習：同步時抓取並保存各練習頁（Hot Potatoes 等頁面），解析題目與答案後寫入課程；
/// 重新解析時只讀本機保存的原始 HTML。原站沒有某種練習頁（404）時，這一課就沒有那一種練習，不算失敗。
/// 既有的練習與題目就地更新（以種類與題號對應），題目編號不變，成員的作答與錯題因此不會因重新解析而遺失。
/// <para>
/// 拼字與聽寫的練習有音檔：聽寫每一句一個單句音檔、聽音拼字一個音檔，同樣下載到媒體資料夾，已下載的不重抓。
/// 音檔下載失敗不影響題目：題目照常保存，失敗原因寫進同步紀錄，下次同步只補缺的音檔。
/// </para>
/// </summary>
public sealed class ExerciseLoader(SourceFetcher fetcher, LessonMediaLoader media)
{
    /// <summary>寫入資料庫前的一題：題目文字、答案與（有的話）單句音檔。</summary>
    private sealed record QuestionData(int Position, string Prompt, string After, string? Hint, IReadOnlyList<string> Answers, string? AudioPath)
    {
        /// <summary>供選詞的選項（二選一、段落選詞）；自由填空時為空。</summary>
        public IReadOnlyList<string> Options { get; init; } = [];

        /// <summary>固定接在作答後面的文字（重組句子的句尾標點）。</summary>
        public string Suffix { get; init; } = string.Empty;
    }

    /// <summary>
    /// 解析並寫入練習（呼叫端負責 SaveChanges）。既有課程必須已載入 <see cref="Lesson.Exercises"/> 與其題目（Include）。
    /// 回傳失敗原因（下次同步重試）；成功時回傳 null。
    /// 主課程頁的練習對應不到答案時不算失敗（重試也不會變），原因加進 <paramref name="warnings"/>（同步紀錄）。
    /// </summary>
    public async Task<string?> LoadAsync(Lesson lesson, bool savedOnly, CancellationToken ct, ICollection<string>? warnings = null)
    {
        var key = new LessonKey(lesson.Date, lesson.Slug);
        var problems = new List<string>();
        foreach (var kind in ExerciseKinds.All)
        {
            var path = ExerciseKinds.PagePath(key, kind);
            string html;
            try
            {
                if (savedOnly)
                {
                    // 沒保存過：原站沒有這一頁，或還沒抓過；保留既有的練習不動
                    if (await fetcher.GetSavedPageAsync(path, ct) is not { } saved) continue;
                    html = saved;
                }
                else
                {
                    html = await fetcher.GetPageAsync(path, ct);
                }
            }
            catch (SourceFetchException ex) when (ex.Status == HttpStatusCode.NotFound)
            {
                lesson.Exercises.RemoveAll(e => e.Kind == kind);
                continue;
            }
            catch (SourceFetchException ex)
            {
                problems.Add($"練習（{path}）{ex.Reason}");
                continue;
            }

            try
            {
                switch (kind)
                {
                    case ExerciseKind.DiscussionQuestions:
                        ApplyCloze(lesson, kind, path, DiscussionQuestionsParser.Parse(html));
                        break;
                    case ExerciseKind.VerbTense:
                        ApplyCloze(lesson, kind, path, HotPotatoesParser.ParseCloze(html));
                        break;
                    case ExerciseKind.WordPairs:
                        ApplyCloze(lesson, kind, path, HotPotatoesParser.ParseWordPairs(html));
                        break;
                    case ExerciseKind.ParagraphChoiceA or ExerciseKind.ParagraphChoiceB:
                        ApplyCloze(lesson, kind, path, HotPotatoesParser.ParseParagraphChoice(html));
                        break;
                    case ExerciseKind.Articles or ExerciseKind.Prepositions:
                        ApplyCloze(lesson, kind, path, HotPotatoesParser.ParseChoices(html));
                        break;
                    case ExerciseKind.Jumble:
                        ApplyCloze(lesson, kind, path, HotPotatoesParser.ParseJumble(html));
                        break;
                    case ExerciseKind.Dictation:
                        await ApplyDictationAsync(lesson, key, path, html, savedOnly, problems, ct);
                        break;
                    case ExerciseKind.Spelling:
                        await ApplySpellingAsync(lesson, key, path, html, savedOnly, problems, ct);
                        break;
                    case ExerciseKind.NoLetters:
                        ApplyNoLetters(lesson, path, html);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
                }
            }
            catch (Exception ex) when (ex is HotPotatoesParseException or SpellingParseException)
            {
                problems.Add($"練習（{path}）解析失敗：{ex.Message}");
            }
        }

        // 主課程頁上的練習：題目在主課程頁，答案在 PDF 或由課文推出
        try
        {
            if (await MainPageExercises.LoadAsync(fetcher, lesson, savedOnly, warnings ?? [], ct) is { } mainProblem)
            {
                problems.Add($"主課程頁練習的{mainProblem}");
            }
        }
        catch (SourceFetchException ex)
        {
            problems.Add($"主課程頁練習（{lesson.SourcePath}）{ex.Reason}");
        }

        lesson.ExerciseStatus = problems.Count == 0 ? ExerciseStatus.Ready : ExerciseStatus.Failed;
        var error = string.Join("；", problems);
        lesson.ExerciseError = problems.Count == 0 ? null : error[..Math.Min(error.Length, 1000)];
        return lesson.ExerciseError;
    }

    private static Exercise GetOrAdd(Lesson lesson, ExerciseKind kind, string path)
    {
        var exercise = lesson.Exercises.SingleOrDefault(e => e.Kind == kind);
        if (exercise is null)
        {
            exercise = new Exercise { Kind = kind, SourcePath = path };
            lesson.Exercises.Add(exercise);
        }
        exercise.SourcePath = path;
        return exercise;
    }

    private static void ApplyCloze(Lesson lesson, ExerciseKind kind, string path, ClozeExercise parsed)
    {
        var exercise = GetOrAdd(lesson, kind, path);
        exercise.WordBank = [.. parsed.WordBank];
        exercise.Ending = parsed.Ending;
        ApplyQuestions(exercise, [.. parsed.Gaps.Select(g => new QuestionData(g.Position, g.Before, string.Empty, g.Hint, g.Answers, null) { Options = g.Options, Suffix = g.Suffix })]);
    }

    /// <summary>就地更新題目（以題號對應）；至少一題有答案時整個練習才能對答案。</summary>
    private static void ApplyQuestions(Exercise exercise, IReadOnlyList<QuestionData> parsed)
    {
        exercise.HasAnswers = parsed.Any(q => q.Answers.Count > 0);
        exercise.Questions.RemoveAll(q => q.Position >= parsed.Count);
        foreach (var data in parsed)
        {
            var question = exercise.Questions.SingleOrDefault(q => q.Position == data.Position);
            if (question is null)
            {
                question = new ExerciseQuestion { Position = data.Position };
                exercise.Questions.Add(question);
            }
            question.Prompt = data.Prompt;
            question.After = data.After;
            question.Hint = data.Hint;
            question.Options = [.. data.Options];
            question.Suffix = data.Suffix;
            question.Answers = [.. data.Answers];
            question.AudioPath = data.AudioPath;
        }
    }

    // ── 聽寫 ──────────────────────────────────────────────

    /// <summary>
    /// 聽寫：答案句在 <c>-dictations.html</c>；每一句的聽寫頁（<c>-dictation-NN.html</c>）抓下來保存（可重新解析），
    /// 並由頁內的音檔連結下載單句音檔。聽寫頁不存在（404）或沒有音檔連結時，改用原站的命名規則（<c>slug-NN.mp3</c>）。
    /// </summary>
    private async Task ApplyDictationAsync(Lesson lesson, LessonKey key, string path, string answersHtml, bool savedOnly, List<string> problems, CancellationToken ct)
    {
        var sentences = DictationSpellingParser.ParseDictationAnswers(answersHtml);
        var questions = new List<QuestionData>();
        for (var i = 0; i < sentences.Count; i++)
        {
            var audio = await DictationAudioAsync(key, i + 1, savedOnly, problems, ct);
            questions.Add(new QuestionData(i, string.Empty, string.Empty, null, [sentences[i]], audio));
        }
        ApplyQuestions(GetOrAdd(lesson, ExerciseKind.Dictation, path), questions);
    }

    private async Task<string?> DictationAudioAsync(LessonKey key, int number, bool savedOnly, List<string> problems, CancellationToken ct)
    {
        var pagePath = ExerciseKinds.DictationPagePath(key, number);
        string? page = null;
        try
        {
            page = savedOnly ? await fetcher.GetSavedPageAsync(pagePath, ct) : await fetcher.GetPageAsync(pagePath, ct);
        }
        catch (SourceFetchException ex) when (ex.Status == HttpStatusCode.NotFound)
        {
            // 這一句的聽寫頁不存在：照命名規則找音檔
        }
        catch (SourceFetchException ex)
        {
            problems.Add($"聽寫第 {number} 句（{pagePath}）{ex.Reason}");
            return null;
        }

        var fileName = page is null ? null : DictationSpellingParser.ParseAudioFileName(page);
        var sourcePath = fileName is null ? ExerciseKinds.DictationAudioPath(key, number) : $"{key.Folder}/{fileName}";
        return await EnsureAudioAsync(sourcePath, savedOnly, problems, ct);
    }

    // ── 聽音拼字 ──────────────────────────────────────────

    private async Task ApplySpellingAsync(Lesson lesson, LessonKey key, string path, string html, bool savedOnly, List<string> problems, CancellationToken ct)
    {
        var items = DictationSpellingParser.ParseSpelling(html);
        var exercise = GetOrAdd(lesson, ExerciseKind.Spelling, path);
        ApplyQuestions(exercise, [.. items.Select(i => new QuestionData(i.Position, i.Before, i.After, null, i.Answers, null))]);

        if (DictationSpellingParser.ParseAudioFileName(html) is { } fileName)
        {
            exercise.AudioPath = await EnsureAudioAsync($"{key.Folder}/{fileName}", savedOnly, problems, ct);
        }
        else
        {
            problems.Add($"練習（{path}）找不到音檔連結（audio source）");
            exercise.AudioPath = null;
        }
    }

    // ── 去掉字母還原 ──────────────────────────────────────

    /// <summary>每一句一題：題目是只剩標點與字數的遮罩，答案是原句。作答時聽課文音檔（本課的聽力音檔），不另有音檔。</summary>
    private static void ApplyNoLetters(Lesson lesson, string path, string html)
    {
        var sentences = DictationSpellingParser.ParseNoLettersSentences(html);
        ApplyQuestions(
            GetOrAdd(lesson, ExerciseKind.NoLetters, path),
            [.. sentences.Select((s, i) => new QuestionData(i, SentenceText.Mask(s), string.Empty, null, [s], null))]);
    }

    /// <summary>下載音檔到媒體資料夾（已下載的不重抓）；重新解析時只認本機已有的檔案。失敗回傳 null 並記下原因。</summary>
    private async Task<string?> EnsureAudioAsync(string sourcePath, bool savedOnly, List<string> problems, CancellationToken ct)
    {
        var local = LessonMediaLoader.LocalAudioPath(sourcePath);
        if (savedOnly) return media.HasFile(local) ? local : null;
        try
        {
            await media.EnsureFileAsync(sourcePath, local, ct);
            return local;
        }
        catch (SourceFetchException ex)
        {
            problems.Add($"音檔 {sourcePath} {ex.Reason}");
            return null;
        }
    }
}
