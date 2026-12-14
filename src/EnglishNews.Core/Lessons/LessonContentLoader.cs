using EnglishNews.Core.Data;
using EnglishNews.Core.Parsing;
using EnglishNews.Core.Source;
using Microsoft.Extensions.Logging;

namespace EnglishNews.Core.Lessons;

/// <summary>取得原站頁面的方式：同步時抓取（已保存的不重抓），重新解析時只讀本機保存的原始 HTML。</summary>
public delegate Task<string> PageSource(string sourcePath, CancellationToken cancellationToken);

/// <summary>
/// 一課的課文：取得各 Level 頁與 <c>-r.html</c>，解析出各難度的課文段落後寫入課程。
/// 各 Level 頁的 article 是主要來源；某個 Level 頁抓不到或解析不出段落時，改用 <c>-r.html</c> 裡同一難度的課文。
/// 任何一個難度兩處都拿不到時，這一課標成「解析失敗」並記下原因（不保留只有部分難度的課文）。
/// </summary>
public sealed class LessonContentLoader(
    SourceFetcher fetcher,
    ILogger<LessonContentLoader> logger)
{
    /// <summary>同步用：頁面經 <see cref="SourceFetcher"/> 取得（抓過的頁面讀本機，不重抓）。</summary>
    public PageSource Fetching => fetcher.GetPageAsync;

    /// <summary>重新解析用：只讀保存的原始 HTML，絕不連原站。</summary>
    public PageSource SavedOnly => async (path, ct) =>
        await fetcher.GetSavedPageAsync(path, ct) ?? throw new SourceFetchException(path, "沒有保存的原始 HTML");

    /// <summary>
    /// 解析並寫入課文（呼叫端負責 SaveChanges）。回傳失敗原因；成功時回傳 null。
    /// 既有課程必須已載入 <see cref="Lesson.Levels"/>（Include），舊的課文才會被取代。
    /// </summary>
    public async Task<string?> LoadAsync(Lesson lesson, PageSource source, CancellationToken cancellationToken)
    {
        var key = new LessonKey(lesson.Date, lesson.Slug);

        IReadOnlyDictionary<int, IReadOnlyList<string>> graded = new Dictionary<int, IReadOnlyList<string>>();
        string? gradedProblem = null;
        var gradedPath = LessonUrlScheme.GradedReadingsPath(key);
        try
        {
            graded = ReadingParser.ParseGradedReadings(await source(gradedPath, cancellationToken));
        }
        catch (SourceFetchException ex)
        {
            gradedProblem = $"{gradedPath} {ex.Reason}";
        }

        var levels = new List<LessonLevel>();
        var problems = new List<string>();
        foreach (var level in LessonUrlScheme.LevelsOf(lesson.Difficulty))
        {
            var path = LessonUrlScheme.LevelPagePath(key, lesson.Difficulty, level);
            IReadOnlyList<string>? paragraphs = null;
            string problem;
            try
            {
                paragraphs = ReadingParser.ParseLevelPage(await source(path, cancellationToken));
                problem = string.Empty;
            }
            catch (SourceFetchException ex)
            {
                problem = $"Level {level}（{path}）{ex.Reason}";
            }
            catch (ReadingParseException ex)
            {
                problem = $"Level {level}（{path}）{ex.Message}";
            }

            if (paragraphs is null && graded.TryGetValue(level, out var fallback))
            {
                logger.LogInformation("{Lesson} Level {Level} 改用 -r.html 的課文：{Problem}", key.MainPagePath, level, problem);
                paragraphs = fallback;
            }

            if (paragraphs is null)
            {
                problems.Add(problem);
                continue;
            }

            levels.Add(new LessonLevel
            {
                Level = level,
                Paragraphs = [.. paragraphs],
                WordCount = paragraphs.Sum(ReadingText.CountWords),
            });
        }

        if (problems.Count > 0)
        {
            var reason = $"課文解析失敗：{string.Join("；", problems)}"
                + (gradedProblem is null ? "；-r.html 也沒有這些難度的課文" : $"；備援的 {gradedProblem}");
            lesson.ContentStatus = LessonContentStatus.Failed;
            lesson.ContentError = reason.Length > 1000 ? reason[..1000] : reason;
            lesson.Levels.Clear();
            return lesson.ContentError;
        }

        // 舊的難度隨 Clear 標成刪除（EF Core 會先刪後加，不會撞到 (LessonId, Level) 唯一索引）
        lesson.Levels.Clear();
        lesson.Levels.AddRange(levels);
        lesson.ContentStatus = LessonContentStatus.Ready;
        lesson.ContentError = null;
        return null;
    }
}
