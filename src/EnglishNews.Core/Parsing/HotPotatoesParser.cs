using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace EnglishNews.Core.Parsing;

/// <summary>
/// 填空題的一個空格。<paramref name="Before"/> 是上一個空格之後到這個空格之前的課文（段落換行以 <c>\n</c> 表示），
/// <paramref name="Hint"/> 是提示（動詞時態填空是要變化的原形動詞），<paramref name="Answers"/> 是所有可接受的答案（解析不到時為空）。
/// </summary>
public sealed record ClozeGap(int Position, string Before, string? Hint, IReadOnlyList<string> Answers)
{
    /// <summary>這一格能選的項目（冠詞、介系詞的下拉選單；重組句子是要排列的字詞）；打字作答的題型為空。</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>固定接在作答後面的文字（重組句子的句尾標點）。</summary>
    public string Suffix { get; init; } = string.Empty;
}

/// <summary>一頁 Hot Potatoes 填空題（JCloze）：題目說明的字庫、各空格，以及最後一個空格之後的課文。</summary>
public sealed record ClozeExercise(IReadOnlyList<string> WordBank, IReadOnlyList<ClozeGap> Gaps, string Ending);

/// <summary>Hot Potatoes 頁面的格式不符預期（原站改版）。</summary>
public sealed class HotPotatoesParseException(string message) : Exception(message);

/// <summary>
/// 解析原站的 Hot Potatoes 練習頁。題目在頁面 HTML（<c>.ClozeBody</c> 內的 <c>GapSpan</c>），
/// 答案不在畫面上，而在頁內 JavaScript 的 <c>I</c> 多維陣列：<c>I[n][1][m][0]</c> 是第 n 個空格的第 m 個可接受答案，
/// 字串以 <c>\uXXXX</c> 跳脫。
/// </summary>
public static partial class HotPotatoesParser
{
    [GeneratedRegex(@"\[(?<a>[^\[\]/]+)\s*/\s*(?<b>[^\[\]/]+)\]\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PairOptions();

    /// <summary>二選一：從每格前的 [甲 / 乙] 取選項；答案仍以頁內 JS 為準。</summary>
    public static ClozeExercise ParseWordPairs(string html)
    {
        var parsed = ParseCloze(html);
        var gaps = parsed.Gaps.Select(g =>
        {
            var match = PairOptions().Match(g.Before);
            if (!match.Success) throw new HotPotatoesParseException($"第 {g.Position + 1} 格找不到兩個選項");
            return g with { Before = g.Before[..match.Index], Hint = null,
                Options = [match.Groups["a"].Value.Trim(), match.Groups["b"].Value.Trim()] };
        }).ToList();
        return parsed with { WordBank = [], Gaps = gaps };
    }

    /// <summary>段落選詞：原站 hotpots.js 以答案建立字庫；按字母排序，不讓順序透露答案。</summary>
    public static ClozeExercise ParseParagraphChoice(string html)
    {
        var parsed = ParseCloze(html);
        var bank = parsed.Gaps.SelectMany(g => g.Answers).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToList();
        return parsed with { WordBank = bank, Gaps = parsed.Gaps.Select(g => g with { Hint = null, Options = bank }).ToList() };
    }
    [GeneratedRegex(@"I\[(?<n>\d+)\]\[1\]\[(?<m>\d+)\]\[0\]\s*=\s*'(?<s>(?:[^'\\]|\\.)*)'\s*;", RegexOptions.CultureInvariant)]
    private static partial Regex AnswerAssignment();

    [GeneratedRegex(@"^GapSpan(?<n>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex GapSpanId();

    [GeneratedRegex(@"[ \t\r\f\v\u00A0]+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^\s*\d+\s*\.\s*", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingNumber();

    /// <summary>
    /// 頁內 <c>I</c> 陣列裡每個空格的可接受答案（依空格編號；同一空格的答案依原站順序、去除重複）。
    /// 找不到任何答案時回傳空字典。
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<string>> ParseAnswers(string html)
    {
        var answers = new SortedDictionary<int, SortedDictionary<int, string>>();
        foreach (Match match in AnswerAssignment().Matches(html))
        {
            var gap = int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
            var index = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
            var text = Spaces().Replace(DecodeJsString(match.Groups["s"].Value), " ").Trim();
            if (text.Length == 0) continue;
            if (!answers.TryGetValue(gap, out var list)) answers[gap] = list = [];
            list[index] = text;
        }
        return answers.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<string>)kv.Value.Values.Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// 解析填空題（動詞時態填空 <c>-grammar</c> 等 JCloze 頁）：課文、空格與答案。
    /// 題目說明（<c>#Instructions</c>）是字庫；字庫的字數和空格數相同時，依序作為每一格的提示。
    /// 某一格在 <c>I</c> 陣列沒有答案時，該格的 <see cref="ClozeGap.Answers"/> 為空（「此題沒有答案」）。
    /// </summary>
    public static ClozeExercise ParseCloze(string html) => ParseCore(html, hintsFromWordBank: true);

    /// <summary>
    /// 解析選擇題式的填空（冠詞 <c>-articles</c>、介系詞 <c>-prepositions</c>）：每個空格是一個下拉選單，
    /// 選項取自 <c>&lt;select&gt;</c> 的 <c>&lt;option&gt;</c>（每一格各自的選項，空白選項不算）。
    /// 題目說明裡的字庫只是選項的總表（畫面上就是下拉選單），不是逐格提示，所以不當作提示，也不保留。
    /// 有任何一格找不到選項就視為原站改版。
    /// </summary>
    public static ClozeExercise ParseChoices(string html)
    {
        var exercise = ParseCore(html, hintsFromWordBank: false);
        var missing = exercise.Gaps.FirstOrDefault(g => g.Options.Count == 0);
        if (missing is not null) throw new HotPotatoesParseException($"第 {missing.Position + 1} 個空格找不到選項（select／option）");
        return exercise with { WordBank = [] };
    }

    /// <summary>
    /// 解析重組句子（<c>-jumble</c>）：每題是「編號. 打亂順序的字詞 .」，後面接一個輸入框；答案是排好的整句。
    /// 題目去掉編號，字詞依原站順序成為 <see cref="ClozeGap.Options"/>（同一個字可以出現多次，各自是一個字詞），
    /// 句尾單獨成一個字詞的標點（例如 <c>.</c>）不參與排列，固定接在作答後面（<see cref="ClozeGap.Suffix"/>）。
    /// </summary>
    public static ClozeExercise ParseJumble(string html)
    {
        var cloze = ParseCore(html, hintsFromWordBank: false);
        var gaps = new List<ClozeGap>();
        foreach (var gap in cloze.Gaps)
        {
            var text = LeadingNumber().Replace(gap.Before.Replace('\n', ' '), string.Empty);
            var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var suffix = new StringBuilder();
            while (words.Count > 1 && words[^1].All(char.IsPunctuation))
            {
                suffix.Insert(0, words[^1]);
                words.RemoveAt(words.Count - 1);
            }
            if (words.Count == 0) throw new HotPotatoesParseException($"第 {gap.Position + 1} 題找不到要重組的字詞");
            gaps.Add(gap with { Before = string.Join(' ', words) + (suffix.Length > 0 ? " " + suffix : string.Empty), Options = words, Suffix = suffix.ToString() });
        }
        // 說明文字（「The 10 sentences」）不是字庫
        return new ClozeExercise([], gaps, cloze.Ending);
    }

    private static ClozeExercise ParseCore(string html, bool hintsFromWordBank)
    {
        var document = new HtmlParser().ParseDocument(html);
        var body = document.QuerySelector(".ClozeBody")
            ?? throw new HotPotatoesParseException("找不到填空題內容（.ClozeBody）");

        var parts = new List<(string Text, int? Gap, IReadOnlyList<string> Options)>();
        var text = new StringBuilder();
        Walk(body, text, parts);
        var ending = Normalize(text.ToString()).TrimEnd();

        if (parts.Count == 0) throw new HotPotatoesParseException("填空題沒有任何空格（GapSpan）");
        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i].Gap != i) throw new HotPotatoesParseException($"空格編號不連續：第 {i + 1} 個空格是 GapSpan{parts[i].Gap}");
        }

        var instructions = document.QuerySelector("#Instructions");
        var wordBank = instructions is null
            ? []
            // 字庫以 <br> 分行，TextContent 會把兩行的字黏在一起，所以逐段文字取出再切
            : string.Join(" ", instructions.Descendants<IText>().Select(t => t.Data))
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var hints = hintsFromWordBank && wordBank.Count == parts.Count;

        var answers = ParseAnswers(html);
        var gaps = parts.Select((p, i) => new ClozeGap(
            i,
            p.Text,
            hints ? wordBank[i] : null,
            answers.TryGetValue(i, out var accepted) ? accepted : []) { Options = p.Options }).ToList();
        return new ClozeExercise(wordBank, gaps, ending);
    }

    /// <summary>依序走過填空題內容：文字累積起來，遇到空格就把累積的文字當成這一格之前的課文。</summary>
    /// <summary>空格裡下拉選單的選項（空白選項不算，保留原站順序）；不是下拉選單時為空。</summary>
    private static List<string> OptionsOf(IElement gap) => [.. gap.QuerySelectorAll("option")
        .Select(o => Spaces().Replace(o.GetAttribute("value") ?? o.TextContent, " ").Trim())
        .Where(v => v.Length > 0)];

    private static void Walk(INode node, StringBuilder text, List<(string Text, int? Gap, IReadOnlyList<string> Options)> parts)
    {
        foreach (var child in node.ChildNodes)
        {
            switch (child)
            {
                case IText t:
                    // HTML 原始碼裡的換行只是空白；真正的換行來自 br 與區塊元素
                    text.Append(t.Data.Replace('\r', ' ').Replace('\n', ' '));
                    break;
                case IElement { LocalName: "br" }:
                    text.Append('\n');
                    break;
                case IElement e when e.ClassList.Contains("GapSpan"):
                    var match = GapSpanId().Match(e.Id ?? string.Empty);
                    if (!match.Success) throw new HotPotatoesParseException($"無法辨識空格編號：{e.Id}");
                    parts.Add((Normalize(text.ToString()), int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture), OptionsOf(e)));
                    text.Clear();
                    break;
                case IElement { LocalName: "script" or "style" }:
                    break;
                case IElement e:
                    var block = e.LocalName is "p" or "div";
                    if (block) text.Append('\n');
                    Walk(e, text, parts);
                    if (block) text.Append('\n');
                    break;
            }
        }
    }

    /// <summary>
    /// 合併連續空白：一般空白合成一個空格（保留在前後，讓文字與空格之間的距離和原文一致），
    /// 換行（<c>br</c>、區塊）保留，兩個以上連續換行視為分段（<c>\n\n</c>）；開頭與結尾的換行去掉。
    /// </summary>
    private static string Normalize(string raw)
    {
        var result = new StringBuilder();
        var newlines = 0;
        var space = false;
        foreach (var c in raw)
        {
            if (c == '\n') { newlines++; continue; }
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (newlines > 0) { if (result.Length > 0) result.Append(newlines >= 2 ? "\n\n" : "\n"); }
            else if (space) result.Append(' ');
            newlines = 0;
            space = false;
            result.Append(c);
        }
        if (newlines == 0 && space) result.Append(' ');
        return result.ToString();
    }

    /// <summary>解開 JavaScript 單引號字串的跳脫（<c>\uXXXX</c>、<c>\'</c>、<c>\\</c> 等）。</summary>
    internal static string DecodeJsString(string s)
    {
        var result = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c != '\\' || i + 1 >= s.Length)
            {
                result.Append(c);
                continue;
            }
            var next = s[++i];
            switch (next)
            {
                case 'u' when i + 4 < s.Length && int.TryParse(s.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code):
                    result.Append((char)code);
                    i += 4;
                    break;
                case 'x' when i + 2 < s.Length && int.TryParse(s.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex):
                    result.Append((char)hex);
                    i += 2;
                    break;
                case 'n': result.Append('\n'); break;
                case 't': result.Append('\t'); break;
                default: result.Append(next); break;
            }
        }
        return result.ToString();
    }
}
