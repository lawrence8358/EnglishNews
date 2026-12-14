using EnglishNews.Core.Data;
using EnglishNews.Core.Exercises;
using EnglishNews.Core.Lessons;
using EnglishNews.Core.Media;
using EnglishNews.Core.Source;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnglishNews.Core.Sync;

/// <summary>
/// 一次同步的內容：讀 RSS → 過濾宣傳 → 對每一課（資料庫還沒有的）抓主課程頁並保存原始 HTML
/// → 判斷難度、建立課程 → 抓各難度課文頁並解析課文（<see cref="LessonContentLoader"/>）
/// → 下載各難度的聽力音檔與課程圖片到本機（<see cref="LessonMediaLoader"/>）
/// → 抓取練習頁並解析題目與答案（<see cref="ExerciseLoader"/>）
/// → 把新增課數與失敗項目寫進同步紀錄。一課失敗不影響其他課。
/// 只能經由 <see cref="SyncCoordinator"/> 執行，以保證同一時間只有一個同步。
/// </summary>
internal sealed class SyncRunner(
    EnglishNewsDbContext db,
    SourceFetcher fetcher,
    LessonContentLoader contentLoader,
    VocabularyLoader vocabularyLoader,
    ExerciseLoader exerciseLoader,
    LessonMediaLoader mediaLoader,
    IOptionsMonitor<SyncOptions> syncOptions,
    TimeProvider time,
    ILogger<SyncRunner> logger)
{
    public async Task RunAsync(int runId, CancellationToken cancellationToken)
    {
        var run = await db.SyncRuns.Include(r => r.Failures).SingleAsync(r => r.Id == runId, cancellationToken);
        try
        {
            await SyncLessonsAsync(run, cancellationToken);
            run.Status = run.Failures.Count == 0 ? SyncRunStatus.Succeeded : SyncRunStatus.CompletedWithErrors;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "同步 #{RunId} 失敗", runId);
            run.Failures.Add(new SyncFailure { Item = syncOptions.CurrentValue.RssUrl, Reason = ReasonOf(ex) });
            run.Status = SyncRunStatus.Failed;
        }
        catch (OperationCanceledException)
        {
            run.Failures.Add(new SyncFailure { Item = "同步", Reason = "站台關閉，同步中斷" });
            run.Status = SyncRunStatus.Failed;
        }

        run.FinishedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(CancellationToken.None);
        logger.LogInformation("同步 #{RunId} 結束：{Status}，新增 {Count} 課，失敗 {Failures} 項",
            runId, run.Status, run.NewLessonCount, run.Failures.Count);
    }

    private async Task SyncLessonsAsync(SyncRun run, CancellationToken cancellationToken)
    {
        var items = await ListLessonsAsync(run, cancellationToken);

        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = item.Key;
            var lesson = await db.Lessons.Include(l => l.Levels).Include(l => l.Vocabulary).Include(l => l.Audios)
                .Include(l => l.Exercises).ThenInclude(e => e.Questions)
                .SingleOrDefaultAsync(l => l.Date == key.Date && l.Slug == key.Slug, cancellationToken);
            // 課文、單字、練習與音檔圖片都完成才略過；失敗的內容下次重試，已保存的來源檔與已下載的檔案不重抓。
            // 音檔圖片標成就緒還不夠：音檔記錄或檔案真的不見（或從來沒下載成功）時照樣要補，不必人工重設。
            if (lesson is
                {
                    ContentStatus: LessonContentStatus.Ready,
                    VocabularyStatus: VocabularyStatus.Ready or VocabularyStatus.Missing,
                    MediaStatus: LessonMediaStatus.Ready,
                    ExerciseStatus: ExerciseStatus.Ready,
                } && mediaLoader.IsMediaIntact(lesson)) continue;

            var added = false;
            try
            {
                if (lesson is null)
                {
                    var html = await fetcher.GetPageAsync(key.MainPagePath, cancellationToken);
                    var page = LessonMainPage.Parse(key, html);
                    if (page.Difficulty is not { } difficulty)
                    {
                        throw new SyncItemException("無法由頁內的難度連結判斷 Easier／Harder");
                    }

                    lesson = new Lesson
                    {
                        Date = key.Date,
                        Slug = key.Slug,
                        Title = item.Title,
                        Summary = item.Summary.Length > 0 ? item.Summary : page.Description ?? string.Empty,
                        Difficulty = difficulty,
                        SourcePath = key.MainPagePath,
                        ImageSourcePath = page.ImageSourcePath,
                        CreatedAt = time.GetUtcNow().UtcDateTime,
                    };
                    db.Lessons.Add(lesson);
                    run.NewLessonCount++;
                    added = true;
                }

                // 課文解析失敗時課程照樣建立（課程頁顯示「內容解析失敗」），原因寫進同步紀錄
                if (lesson.ContentStatus != LessonContentStatus.Ready && await contentLoader.LoadAsync(lesson, contentLoader.Fetching, cancellationToken) is { } problem)
                {
                    logger.LogWarning("課程 {Lesson} {Problem}", key.MainPagePath, problem);
                    run.Failures.Add(new SyncFailure { Item = key.MainPagePath, Reason = problem });
                }
                if (await vocabularyLoader.LoadAsync(lesson, savedOnly: false, cancellationToken) is { } vocabularyProblem)
                {
                    run.Failures.Add(new SyncFailure { Item = key.MainPagePath, Reason = vocabularyProblem });
                }

                // 音檔與圖片：只補抓缺的，成功的檔案保留；失敗的原因同樣寫進同步紀錄，課文不受影響。
                // 排在練習之前：練習有十幾個頁面與單句音檔，同步中途被中斷（站台重啟、關閉）時，本文音檔不該是被犧牲的那一個。
                if ((lesson.MediaStatus != LessonMediaStatus.Ready || !mediaLoader.IsMediaIntact(lesson))
                    && await mediaLoader.LoadAsync(lesson, cancellationToken) is { } mediaProblem)
                {
                    logger.LogWarning("課程 {Lesson} {Problem}", key.MainPagePath, mediaProblem);
                    run.Failures.Add(new SyncFailure { Item = key.MainPagePath, Reason = mediaProblem });
                }

                // 練習：抓取並保存練習頁、解析題目與答案；失敗的原因寫進同步紀錄，下次同步重試
                // 對應不到答案的練習（「此題沒有答案」）不算失敗，但原因同樣寫進同步紀錄
                if (lesson.ExerciseStatus != ExerciseStatus.Ready)
                {
                    var unanswered = new List<string>();
                    if (await exerciseLoader.LoadAsync(lesson, savedOnly: false, cancellationToken, unanswered) is { } exerciseProblem)
                    {
                        logger.LogWarning("課程 {Lesson} {Problem}", key.MainPagePath, exerciseProblem);
                        run.Failures.Add(new SyncFailure { Item = key.MainPagePath, Reason = exerciseProblem });
                    }
                    foreach (var reason in unanswered)
                    {
                        logger.LogWarning("課程 {Lesson} 練習對應不到答案：{Reason}", key.MainPagePath, reason);
                        run.Failures.Add(new SyncFailure { Item = key.MainPagePath, Reason = $"此題沒有答案：{reason}" });
                    }
                }
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "同步課程 {Lesson} 失敗", key.MainPagePath);
                DiscardLessonChanges();
                if (added) run.NewLessonCount--;
                run.Failures.Add(new SyncFailure { Item = key.MainPagePath, Reason = ReasonOf(ex) });
                await db.SaveChangesAsync(cancellationToken);
            }
        }
    }

    /// <summary>
    /// 這次同步要處理的課程清單：一般同步讀 RSS；補抓讀原站涵蓋該月份的封存區間頁（只留該月的課程）。
    /// 讀不到清單會讓整次同步失敗（紀錄的失敗項目是那個網址）。
    /// </summary>
    private async Task<IReadOnlyList<RssLesson>> ListLessonsAsync(SyncRun run, CancellationToken cancellationToken)
    {
        if (run.Trigger != SyncTrigger.Backfill)
        {
            var rss = await fetcher.GetFreshTextAsync(new Uri(syncOptions.CurrentValue.RssUrl), cancellationToken);
            return RssFeed.ParseLessons(rss);
        }

        if (run.TargetMonth is null || !DateOnly.TryParseExact(run.TargetMonth + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var month))
        {
            throw new SyncItemException($"補抓的月份不正確：{run.TargetMonth}");
        }
        var path = MonthArchive.PagePath(month);
        // 區間頁會隨新增課程而改變，每次都重新抓，不用本機保存的版本
        var html = await fetcher.GetFreshTextAsync(new Uri(path, UriKind.Relative), cancellationToken);
        var lessons = MonthArchive.ParseLessons(month, html);
        if (lessons.Count == 0)
        {
            run.Failures.Add(new SyncFailure { Item = path, Reason = $"封存區間頁找不到 {run.TargetMonth} 的任何課程連結" });
        }
        return lessons;
    }

    /// <summary>丟掉這一課未存成功的變更（新增的課程與課文、對既有課程的修改），避免影響後面的課。</summary>
    private void DiscardLessonChanges()
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.Entity is Lesson or LessonLevel or LessonVocabulary or LessonAudio or Exercise or ExerciseQuestion).ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.State = EntityState.Detached;
                    break;
                case EntityState.Modified or EntityState.Deleted:
                    entry.CurrentValues.SetValues(entry.OriginalValues);
                    entry.State = EntityState.Unchanged;
                    break;
            }
        }
    }

    private static string ReasonOf(Exception ex) => ex switch
    {
        SourceFetchException fetch => fetch.Reason,
        SyncItemException item => item.Message,
        FormatException format => format.Message,
        _ => $"{ex.GetType().Name}：{ex.Message}",
    };

    private sealed class SyncItemException(string message) : Exception(message);
}
