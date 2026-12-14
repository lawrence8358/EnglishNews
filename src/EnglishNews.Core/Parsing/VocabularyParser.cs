using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using UglyToad.PdfPig;

namespace EnglishNews.Core.Parsing;

public sealed record VocabularyWord(int Position, string Word, string? Definition, string? Example);

/// <summary>Vocabulary 的左右欄是配對題，不可按同列直接配對；解釋須經 PDF 答案核對。</summary>
public static partial class VocabularyParser
{
    public static string ReadPdfAnswers(byte[] bytes)
    {
        using var pdf = PdfDocument.Open(bytes);
        // 答案通常在末頁，但不把頁碼當契約；找到答案區段便停止，避免每課解碼整份 PDF。
        for (var page = pdf.NumberOfPages; page > 0; page--)
        {
            var text = string.Join(" ", pdf.GetPage(page).GetWords().Select(w => w.Text));
            if (AnswerBlock().IsMatch(text)) return text;
        }
        return string.Empty;
    }

    public static IReadOnlyList<VocabularyWord> Parse(string html, string? answersText = null)
    {
        var document = new HtmlParser().ParseDocument(html);
        var section = document.QuerySelectorAll("h3")
            .FirstOrDefault(h => Clean(h.TextContent).Equals("Vocabulary", StringComparison.OrdinalIgnoreCase))
            ?.Closest(".section");
        if (section is null) return [];

        var words = new List<(int Position, string Word)>();
        var definitions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in section.QuerySelectorAll("table tr"))
        {
            var cells = row.QuerySelectorAll("td");
            if (cells.Length != 4) continue;
            if (!int.TryParse(Clean(cells[0].TextContent).TrimEnd('.'), out var position)) continue;
            var word = Clean(cells[1].TextContent);
            if (word.Length == 0) continue;
            words.Add((position, word));
            definitions[Clean(cells[2].TextContent).TrimEnd('.')] = Clean(cells[3].TextContent);
        }

        var answers = ParseAnswers(answersText ?? "");
        IReadOnlyList<string> paragraphs;
        try { paragraphs = ReadingParser.ParseLevelPage(html); }
        catch (ReadingParseException) { paragraphs = []; }
        var sentences = paragraphs.SelectMany(ReadingText.SplitSentences).ToArray();

        return words.DistinctBy(w => w.Position).OrderBy(w => w.Position).Select(w =>
        {
            var match = new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(w.Word).Replace(@"\ ", @"\s+") + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var definition = answers.TryGetValue(w.Position, out var letter) && definitions.TryGetValue(letter, out var meaning) ? meaning : null;
            return new VocabularyWord(w.Position, w.Word, definition, sentences.FirstOrDefault(s => match.IsMatch(s)));
        }).ToArray();
    }

    private static Dictionary<int, string> ParseAnswers(string text)
    {
        // 只讀 ANSWERS 之下的 VOCABULARY 區段，避免誤取同義字、選擇題等編號答案。
        var block = AnswerBlock().Match(text);
        if (!block.Success) return [];
        var pairs = AnswerPair().Matches(block.Groups[1].Value)
            .Select(m => (Number: int.Parse(m.Groups[1].Value), Letter: m.Groups[2].Value.ToLowerInvariant())).ToArray();
        // 答案有重複編號或重複字母時不猜測。
        if (pairs.Select(p => p.Number).Distinct().Count() != pairs.Length || pairs.Select(p => p.Letter).Distinct().Count() != pairs.Length) return [];
        return pairs.ToDictionary(p => p.Number, p => p.Letter);
    }

    private static string Clean(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"ANSWERS\s+VOCABULARY\s*\(p\.?\s*\d+\)\s*((?:\d+\s*\.\s*[a-z]\s*)+)", RegexOptions.IgnoreCase)]
    private static partial Regex AnswerBlock();
    [GeneratedRegex(@"(\d+)\s*\.\s*([a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex AnswerPair();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
