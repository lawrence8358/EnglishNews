using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using EnglishNews.Core.Lessons;

namespace EnglishNews.Core.Sync;

/// <summary>
/// 補抓用的月份：驗證使用者選的年月（格式 <c>yyyy-MM</c>，不可早於 2000 年、不可晚於本月），
/// 並解析原站涵蓋該月份的封存區間頁（四個月一頁）。
/// </summary>
public static partial class MonthArchive
{
    /// <summary>原站網址的月份資料夾只有兩位數年份，所以最早只能到 2000 年 1 月。</summary>
    public static readonly DateOnly Earliest = new(2000, 1, 1);

    [GeneratedRegex(@"^(?<year>\d{4})-(?<month>\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex MonthPattern();

    /// <summary>
    /// 驗證補抓的月份。成功時 <paramref name="month"/> 是該月 1 日；失敗時 <paramref name="error"/> 是給使用者看的說明。
    /// </summary>
    public static bool TryParse(string? text, TimeProvider time, out DateOnly month, out string error)
    {
        month = default;
        var match = MonthPattern().Match(text?.Trim() ?? string.Empty);
        if (!match.Success
            || !int.TryParse(match.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(match.Groups["month"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number is < 1 or > 12)
        {
            error = "請輸入合法的年月，格式為 yyyy-MM（例如 2026-11）";
            return false;
        }

        var candidate = new DateOnly(year, number, 1);
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        if (candidate > new DateOnly(today.Year, today.Month, 1))
        {
            error = "不能補抓還沒到的月份，請選本月或更早的月份";
            return false;
        }
        if (candidate < Earliest)
        {
            error = "原站的課程網址從 2000 年起算，請選 2000 年 1 月之後的月份";
            return false;
        }

        month = candidate;
        error = string.Empty;
        return true;
    }

    /// <summary>補抓紀錄上顯示的月份，例如 <c>2026-11</c>。</summary>
    public static string Format(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>
    /// 原站涵蓋該月份的封存區間頁相對路徑。原站沒有單月列表頁，封存頁是四個月一頁的區間頁
    /// <c>yyMM-yyMM.html</c>，區間固定為 11–02、03–06、07–10：2026 年 11 月屬於 <c>2611-2702.html</c>，
    /// 2027 年 1 月也在同一頁；2026 年 8 月是 <c>2607-2610.html</c>；2012 年 4 月是 <c>1203-1206.html</c>。
    /// </summary>
    public static string PagePath(DateOnly month)
    {
        var (startYear, startMonth, endYear, endMonth) = month.Month switch
        {
            >= 11 => (month.Year, 11, month.Year + 1, 2),
            <= 2 => (month.Year - 1, 11, month.Year, 2),
            <= 6 => (month.Year, 3, month.Year, 6),
            _ => (month.Year, 7, month.Year, 10),
        };
        return string.Create(CultureInfo.InvariantCulture, $"{startYear % 100:00}{startMonth:00}-{endYear % 100:00}{endMonth:00}.html");
    }

    /// <summary>
    /// 從封存區間頁取出這個月的課程：區間頁涵蓋四個月，只留連到 <c>YYMM/YYMMDD-slug[-suffix].html</c> 且資料夾是目標 <c>YYMM</c> 的連結。
    /// 各難度頁（<c>-0</c>、<c>-1</c>、<c>-2</c>、<c>-4</c>、<c>-5</c>）的連結不是另一課，會被略過；
    /// 同一課出現多次只算一次，標題取連結文字（空白時用 slug）。依日期新到舊排列。
    /// </summary>
    public static IReadOnlyList<RssLesson> ParseLessons(DateOnly month, string html)
    {
        var folder = month.ToString("yyMM", CultureInfo.InvariantCulture);
        var document = new HtmlParser().ParseDocument(html);

        var found = new List<RssLesson>();
        foreach (var anchor in document.QuerySelectorAll("a[href]"))
        {
            var href = anchor.GetAttribute("href")!.Split('?', '#')[0].Trim();
            if (!LessonUrlScheme.TryParseMainPage(href, out var key) || key.Folder != folder) continue;

            var text = Regex.Replace(anchor.TextContent, @"\s+", " ").Trim();
            var existing = found.FindIndex(l => l.Key == key);
            if (existing < 0) found.Add(new RssLesson(key, text.Length > 0 ? text : key.Slug, string.Empty));
            else if (found[existing].Title == key.Slug && text.Length > 0) found[existing] = found[existing] with { Title = text };
        }

        // 難度頁（slug 末尾是 -0/-1/-2/-4/-5）：同一天已有去掉後綴的那一課時，它只是同一課的另一個難度
        var keys = found.Select(l => l.Key).ToHashSet();
        return [.. found
            .Where(l => !keys.Any(other => other.Date == l.Key.Date && LessonUrlScheme.LevelSuffixOf(other, l.Key.MainPagePath) is not null))
            .OrderByDescending(l => l.Key.Date)
            .ThenBy(l => l.Key.Slug, StringComparer.Ordinal)];
    }
}
