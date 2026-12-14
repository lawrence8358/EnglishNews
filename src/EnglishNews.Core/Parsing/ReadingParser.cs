using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace EnglishNews.Core.Parsing;

/// <summary>課文解析失敗（找不到課文區塊或段落），訊息會寫進同步紀錄。</summary>
public sealed class ReadingParseException(string message) : Exception(message);

/// <summary>
/// 解析原站的課文：
/// <list type="bullet">
/// <item>各 Level 頁（含主課程頁）：課文在 <c>#primary article</c>，段落以 <c>&lt;br&gt;&lt;br&gt;</c> 分隔。</item>
/// <item><c>-r.html</c>（All 4／3 Graded Readings）：每個難度以 <c>p.extra</c>「… - Level N」開頭，課文是其後的 <c>p[align=left]</c>。</item>
/// </list>
/// 只取課文區塊，並先移除區塊內的廣告、分享按鈕、宣傳區塊與腳本，輸出純文字段落。
/// </summary>
public static partial class ReadingParser
{
    /// <summary>課文區塊內一律移除的元素：腳本、廣告、分享按鈕、表單與嵌入內容。</summary>
    private const string NoiseSelector =
        "script, style, noscript, template, iframe, ins, object, embed, form, button, img, svg, video, audio, " +
        ".adsbygoogle, .sharing, .twitter-share-button, .fb-like, #social-media-list, #ebook-ad-insert, " +
        "[class*='advert'], [id*='advert'], [class~='ad'], [class~='ads'], [class^='ad-'], [id^='ad-'], [id^='div-gpt']";

    /// <summary>就算出現在課文區塊裡也不是課文的宣傳句（原站在課文前後放的固定文案）。</summary>
    private static readonly string[] PromoPrefixes =
    [
        "Try the same news story at these",
        "Make sure you try all of the online activities",
    ];

    /// <summary>整段只有這幾個字時也是宣傳或導覽，不是課文（只比對整段，避免誤刪以 Sources 開頭的課文）。</summary>
    private static readonly string[] PromoExact = ["Sources", "PRINT ALL READINGS (PDF)", "SPEED READING", "MORE"];

    [GeneratedRegex(@"\bLevel\s+(?<level>[0-6])\b", RegexOptions.CultureInvariant)]
    private static partial Regex LevelLabel();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>
    /// 解析一個 Level 頁（<c>-0.html</c>…、主課程頁）的課文段落。找不到課文或沒有任何段落時丟出 <see cref="ReadingParseException"/>。
    /// </summary>
    public static IReadOnlyList<string> ParseLevelPage(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        var article = document.QuerySelector("#primary article") ?? document.QuerySelector("article")
            ?? throw new ReadingParseException("找不到課文區塊（article）");

        RemoveNoise(article);
        var paragraphs = article.QuerySelectorAll("p").Count > 0
            ? article.QuerySelectorAll("p").SelectMany(SplitParagraphs).ToList()
            : SplitParagraphs(article).ToList();

        paragraphs = paragraphs.Where(p => !IsPromo(p)).ToList();
        return paragraphs.Count > 0 ? paragraphs : throw new ReadingParseException("課文區塊裡沒有任何段落");
    }

    /// <summary>
    /// 解析 <c>-r.html</c>：回傳各 Level 的課文段落（Easier 課 0–3，Harder 課 4–6）。找不到任何難度時回傳空集合。
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<string>> ParseGradedReadings(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        var result = new SortedDictionary<int, IReadOnlyList<string>>();

        foreach (var label in document.QuerySelectorAll("p.extra"))
        {
            var match = LevelLabel().Match(label.TextContent);
            if (!match.Success) continue;
            var level = int.Parse(match.Groups["level"].Value, System.Globalization.CultureInfo.InvariantCulture);

            var paragraphs = new List<string>();
            for (var next = label.NextElementSibling; next is not null; next = next.NextElementSibling)
            {
                if (next.ClassList.Contains("extra")) break; // 下一個難度
                if (next.LocalName != "p") continue;
                if (next.ClassList.Contains("ExerciseSubtitle"))
                {
                    // 課文之後接的是速讀、更多活動等連結區，課文到此為止
                    if (paragraphs.Count > 0) break;
                    continue; // 課文前的小標（例如 Level 2 的「Slowest」）
                }
                if (!string.Equals(next.GetAttribute("align"), "left", StringComparison.OrdinalIgnoreCase)) continue;

                RemoveNoise(next);
                paragraphs.AddRange(SplitParagraphs(next).Where(p => !IsPromo(p)));
            }

            if (paragraphs.Count > 0 && !result.ContainsKey(level)) result[level] = paragraphs;
        }

        return result;
    }

    private static void RemoveNoise(IElement root)
    {
        foreach (var element in root.QuerySelectorAll(NoiseSelector).ToList()) element.Remove();
        foreach (var comment in root.Descendants<IComment>().ToList()) comment.Remove();
    }

    /// <summary>
    /// 把一個 &lt;p&gt;（或任意區塊）依連續兩個以上的 &lt;br&gt; 切成段落；單一 &lt;br&gt; 視為空白。
    /// </summary>
    private static IEnumerable<string> SplitParagraphs(IElement block)
    {
        var current = new StringBuilder();
        var pendingBreaks = 0;

        foreach (var node in Flatten(block))
        {
            if (node is IElement { LocalName: "br" })
            {
                pendingBreaks++;
                continue;
            }

            var text = node.TextContent;
            if (string.IsNullOrWhiteSpace(text))
            {
                current.Append(' ');
                continue;
            }

            if (pendingBreaks >= 2)
            {
                var paragraph = Normalize(current.ToString());
                if (paragraph.Length > 0) yield return paragraph;
                current.Clear();
            }
            else if (pendingBreaks == 1)
            {
                current.Append(' ');
            }
            pendingBreaks = 0;
            current.Append(text);
        }

        var last = Normalize(current.ToString());
        if (last.Length > 0) yield return last;
    }

    /// <summary>依文件順序列出文字節點與 &lt;br&gt;。</summary>
    private static IEnumerable<INode> Flatten(INode node)
    {
        foreach (var child in node.ChildNodes)
        {
            if (child is IText || child is IElement { LocalName: "br" })
            {
                yield return child;
            }
            else if (child is IElement)
            {
                foreach (var inner in Flatten(child)) yield return inner;
            }
        }
    }

    private static string Normalize(string text) =>
        Whitespace().Replace(text.Replace(' ', ' '), " ").Trim();

    private static bool IsPromo(string paragraph) =>
        PromoPrefixes.Any(prefix => paragraph.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        || PromoExact.Any(text => string.Equals(paragraph, text, StringComparison.OrdinalIgnoreCase));
}
