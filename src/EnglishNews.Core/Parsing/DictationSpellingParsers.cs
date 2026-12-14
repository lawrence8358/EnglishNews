using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;

namespace EnglishNews.Core.Parsing;

/// <summary>聽寫、拼字、去掉字母還原頁的格式不符預期（原站改版）。</summary>
public sealed class SpellingParseException(string message) : Exception(message);

/// <summary>聽音拼字的一題（一行）：<paramref name="Before"/> 空格之前的文字、<paramref name="After"/> 空格之後的文字。</summary>
public sealed record SpellingItem(int Position, string Before, string After, IReadOnlyList<string> Answers);

/// <summary>
/// 解析原站「拼字與聽寫」相關頁面。
/// <list type="bullet">
/// <item><c>-dictations.html</c>：10 句答案句，每句在 <c>Answer to Dictation N</c> 標題後的段落。</item>
/// <item><c>-dictation-NN.html</c>、<c>-spelling.html</c>：頁內 <c>&lt;audio&gt;&lt;source src="….mp3"&gt;</c> 是這一句／這一頁的音檔。</item>
/// <item><c>-spelling.html</c>：Hot Potatoes 填空，一行一題（<c>1. 空格前 [空格] 空格後</c>），答案在頁內 <c>I</c> 陣列。</item>
/// <item><c>-rb.html</c>：TexToys Rhubarb，整篇課文以 <c>Words[n]</c> 一個字（或標點）一格存在頁內 JS。</item>
/// </list>
/// </summary>
public static partial class DictationSpellingParser
{
    [GeneratedRegex(@"^\s*Answer to Dictation\s+(?<n>\d+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex AnswerTitle();

    [GeneratedRegex(@"(?<![A-Za-z])Words\[(?<i>\d+)\]\s*=\s*'(?<s>(?:[^'\\]|\\.)*)'\s*;", RegexOptions.CultureInvariant)]
    private static partial Regex WordAssignment();

    [GeneratedRegex(@"^(?:(?<after>[^\n]*)\n)?(?<n>\d+)\.\s*(?<before>.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex LineStart();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_\-]*\.mp3$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeAudioName();

    private const string NewParagraph = "xxxNewParaxxx";

    /// <summary>
    /// 聽寫答案頁（<c>-dictations.html</c>）的答案句，依句號 1、2、3…。句號必須連續從 1 開始。
    /// </summary>
    public static IReadOnlyList<string> ParseDictationAnswers(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        var sentences = new SortedDictionary<int, string>();
        foreach (var title in document.QuerySelectorAll("p"))
        {
            var match = AnswerTitle().Match(title.TextContent);
            if (!match.Success) continue;
            // 標題後面第一個有字的段落就是答案句（中間的「Go to Dictation N」連結段落在答案之後）
            var sentence = title.NextElementSibling is { LocalName: "p" } next ? Clean(next.TextContent) : string.Empty;
            if (sentence.Length == 0) continue;
            sentences[int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture)] = sentence;
        }

        if (sentences.Count == 0) throw new SpellingParseException("聽寫答案頁找不到任何答案句（Answer to Dictation）");
        if (!sentences.Keys.SequenceEqual(Enumerable.Range(1, sentences.Count)))
        {
            throw new SpellingParseException($"聽寫答案句的編號不連續：{string.Join("、", sentences.Keys)}");
        }
        return [.. sentences.Values];
    }

    /// <summary>
    /// 頁內第一個 MP3 的檔名（不含資料夾，已驗證只含英數字、底線與連字號）；頁面沒有可用的音檔連結時回傳 null。
    /// 只取檔名：音檔一律從這一課的資料夾下載，不跟著頁面上的其他路徑或網址走。
    /// </summary>
    public static string? ParseAudioFileName(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        foreach (var source in document.QuerySelectorAll("audio[src], audio source[src]"))
        {
            var src = source.GetAttribute("src")!.Split('?', '#')[0];
            var name = src[(src.LastIndexOf('/') + 1)..];
            if (SafeAudioName().IsMatch(name)) return name;
        }
        return null;
    }

    /// <summary>聽音拼字頁（<c>-spelling.html</c>）：一行一題，空格前後的文字與答案。</summary>
    public static IReadOnlyList<SpellingItem> ParseSpelling(string html)
    {
        ClozeExercise cloze;
        try
        {
            cloze = HotPotatoesParser.ParseCloze(html);
        }
        catch (HotPotatoesParseException ex)
        {
            throw new SpellingParseException(ex.Message);
        }

        // ParseCloze 把「上一個空格之後到這個空格之前」的文字給下一題：第 i 題的前半行，連同上一題的後半行（以換行分開，
        // 後半行只有空白時換行會被吃掉）。每一行開頭是「1. 」這樣的題號，用它切開。
        var items = new List<SpellingItem>();
        var afters = new string[cloze.Gaps.Count];
        var befores = new string[cloze.Gaps.Count];
        for (var i = 0; i < cloze.Gaps.Count; i++)
        {
            var match = LineStart().Match(cloze.Gaps[i].Before);
            if (!match.Success || int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture) != i + 1)
            {
                throw new SpellingParseException($"拼字題的第 {i + 1} 行不是「{i + 1}. …」的格式");
            }
            befores[i] = match.Groups["before"].Value;
            if (i > 0) afters[i - 1] = match.Groups["after"].Success ? match.Groups["after"].Value : string.Empty;
        }
        afters[^1] = cloze.Ending;
        if (afters.Any(a => a.Contains('\n'))) throw new SpellingParseException("拼字題有一行出現兩個以上的空格");

        for (var i = 0; i < cloze.Gaps.Count; i++)
        {
            items.Add(new SpellingItem(i, befores[i], afters[i].TrimEnd(), cloze.Gaps[i].Answers));
        }
        return items;
    }

    /// <summary>
    /// 去掉字母還原頁（<c>-rb.html</c>）的課文：頁內 <c>Words[n]</c> 依序存每個字與標點（標點自帶前後空白），
    /// <c>xxxNewParaxxx</c> 是分段。回傳切好的句子（不含句尾以外的多餘空白）。
    /// </summary>
    public static IReadOnlyList<string> ParseNoLettersSentences(string html)
    {
        var words = new SortedDictionary<int, string>();
        foreach (Match match in WordAssignment().Matches(html))
        {
            words[int.Parse(match.Groups["i"].Value, CultureInfo.InvariantCulture)] = HotPotatoesParser.DecodeJsString(match.Groups["s"].Value);
        }
        if (words.Count == 0) throw new SpellingParseException("找不到課文（Words 陣列）");
        if (!words.Keys.SequenceEqual(Enumerable.Range(0, words.Count))) throw new SpellingParseException("課文字詞的編號不連續");

        var tokens = words.Values.ToList();
        var sentences = new List<string>();
        var current = new System.Text.StringBuilder();
        var previousWasWord = false;
        void EndSentence()
        {
            var text = Whitespace().Replace(current.ToString(), " ").Trim();
            if (text.Any(char.IsLetterOrDigit)) sentences.Add(text);
            current.Clear();
            previousWasWord = false;
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token == NewParagraph)
            {
                EndSentence();
                continue;
            }

            var isWord = token.Any(char.IsLetterOrDigit);
            if (isWord && previousWasWord) current.Append(' ');
            current.Append(token);
            previousWasWord = isWord;
            if (isWord) continue;

            // 句尾：句號、問號、驚嘆號（自帶尾端空白，或緊接著收尾的引號，或是最後一個符號），收尾的引號跟著這一句
            var trimmed = token.Trim();
            if (trimmed is not ("." or "?" or "!")) continue;
            var closing = i + 1 < tokens.Count && tokens[i + 1] is { Length: > 0 } nextToken && nextToken.TrimEnd() == "\"" && !nextToken.StartsWith(' ');
            if (closing) current.Append(tokens[++i]);
            if (closing || token != trimmed || i + 1 >= tokens.Count) EndSentence();
        }
        EndSentence();

        if (sentences.Count == 0) throw new SpellingParseException("課文沒有任何句子");
        return sentences;
    }

    private static string Clean(string text) => Whitespace().Replace(text, " ").Trim();
}
