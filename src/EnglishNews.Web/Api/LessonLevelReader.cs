using EnglishNews.Core.Data;
using EnglishNews.Core.Lessons;
using EnglishNews.Core.Parsing;
using Microsoft.EntityFrameworkCore;

namespace EnglishNews.Web.Api;

/// <summary>某個難度的課文，連同所屬課程與本課單字標示。</summary>
public sealed record MarkedLevelText(Lesson Lesson, int Level, int WordCount, IReadOnlyList<IReadOnlyList<MarkedSentence>> Paragraphs);

/// <summary>取得某個難度的課文與單字標示；課文端點與課文筆記單共用，兩邊的內容與錯誤才會一致。</summary>
public static class LessonLevelReader
{
    /// <summary>
    /// 讀到課文就交給 <paramref name="respond"/> 產生回應。課程不存在、難度不屬於這一課（例如 Easier 課的 Level 4）回 404；
    /// 課文還沒有或解析失敗回 409，原因在課程的 contentError。
    /// </summary>
    public static async Task<IResult> ReadAsync(EnglishNewsDbContext db, int id, int level, Func<MarkedLevelText, IResult> respond, CancellationToken ct)
    {
        var found = await db.Lessons.AsNoTracking().Include(l => l.Levels).Include(l => l.Vocabulary).AsSplitQuery().SingleOrDefaultAsync(l => l.Id == id, ct);
        if (found is null) return LessonEndpoints.NotFound();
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
        return respond(new MarkedLevelText(found, text.Level, text.WordCount,
            [.. text.Paragraphs.Select(p => (IReadOnlyList<MarkedSentence>)[.. ReadingText.SplitSentences(p).Select(s => new MarkedSentence(s, matcher.Find(s)))])]));
    }
}
