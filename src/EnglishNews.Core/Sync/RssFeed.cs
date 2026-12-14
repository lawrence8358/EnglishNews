using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using EnglishNews.Core.Lessons;

namespace EnglishNews.Core.Sync;

/// <summary>RSS 中的一課。</summary>
public sealed record RssLesson(LessonKey Key, string Title, string Summary);

/// <summary>讀原站 RSS：只留下連到課程網址的項目，姊妹站宣傳（連到其他網站）一律略過。</summary>
public static partial class RssFeed
{
    // 描述開頭的日期，例如「Dec 10, 2026. 」
    [GeneratedRegex(@"^[A-Z][a-z]{2,8}\.? \d{1,2}, \d{4}\.\s*", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingDate();

    /// <summary>去掉描述開頭的日期（例如「Dec 10, 2026. 」）。</summary>
    public static string StripLeadingDate(string description) => LeadingDate().Replace(description, string.Empty);

    public static IReadOnlyList<RssLesson> ParseLessons(string xml)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml.Trim());
        }
        catch (XmlException ex)
        {
            throw new FormatException($"RSS 不是合法的 XML：{ex.Message}", ex);
        }

        var lessons = new List<RssLesson>();
        foreach (var item in document.Descendants("item"))
        {
            var link = item.Element("link")?.Value.Trim();
            if (string.IsNullOrEmpty(link) || !LessonUrlScheme.TryParseMainPage(link, out var key)) continue;
            if (lessons.Any(l => l.Key == key)) continue;

            var title = item.Element("title")?.Value.Trim() ?? key.Slug;
            var summary = StripLeadingDate(item.Element("description")?.Value.Trim() ?? string.Empty);
            lessons.Add(new RssLesson(key, title, summary));
        }
        return lessons;
    }
}
