using AngleSharp.Html.Parser;
using EnglishNews.Core.Lessons;

namespace EnglishNews.Core.Sync;

/// <summary>同步建立課程時需要的主課程頁資訊。</summary>
public sealed record LessonMainPage(Difficulty? Difficulty, string? ImageSourcePath, string? Description = null)
{
    /// <summary>
    /// 從主課程頁的原始 HTML 取出：難度類別（依頁內連到的其他難度頁網址判斷，見 <see cref="LessonUrlScheme.Classify"/>）
    /// 與課程圖片（og:image，換成原站的相對路徑）。
    /// </summary>
    public static LessonMainPage Parse(LessonKey key, string html)
    {
        var document = new HtmlParser().ParseDocument(html);

        var hrefs = document.QuerySelectorAll("a[href]").Select(a => a.GetAttribute("href")!);
        var difficulty = LessonUrlScheme.Classify(key, hrefs);

        var image = document.QuerySelector("meta[property='og:image']")?.GetAttribute("content");
        // 補抓沒有 RSS 的摘要，改用頁面的描述（去掉開頭的日期）
        var description = document.QuerySelector("meta[property='og:description']")?.GetAttribute("content")
            ?? document.QuerySelector("meta[name='description']")?.GetAttribute("content");
        return new LessonMainPage(difficulty, ToSourcePath(key, image), string.IsNullOrWhiteSpace(description) ? null : RssFeed.StripLeadingDate(description.Trim()));
    }

    private static string? ToSourcePath(LessonKey key, string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var baseUri = new Uri($"https://breakingnewsenglish.com/{key.MainPagePath}");
        if (!Uri.TryCreate(baseUri, url.Trim(), out var absolute)) return null;
        if (!absolute.Host.EndsWith("breakingnewsenglish.com", StringComparison.OrdinalIgnoreCase)) return null;
        return absolute.AbsolutePath.TrimStart('/');
    }
}
