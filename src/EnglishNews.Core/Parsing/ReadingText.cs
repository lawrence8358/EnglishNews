using System.Text.RegularExpressions;

namespace EnglishNews.Core.Parsing;

/// <summary>課文文字的共用規則：算字數、把段落切成句子（速讀模式逐句亮起用）。</summary>
public static partial class ReadingText
{
    // 句點後面接這些縮寫時不算句尾
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "Mr", "Mrs", "Ms", "Dr", "Prof", "Sr", "Jr", "St", "Mt", "vs", "etc", "e.g", "i.e", "U.S", "U.K", "U.N", "Gov", "Gen", "Sen", "Rep", "Inc", "Ltd", "Co", "Corp", "Jan", "Feb", "Mar", "Apr", "Jun", "Jul", "Aug", "Sep", "Sept", "Oct", "Nov", "Dec",
    };

    [GeneratedRegex(@"[A-Za-z0-9]+(?:['’\-.,][A-Za-z0-9]+)*", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    // 句尾：. ! ? 後面可接引號或右括號，再接空白；下一句以大寫字母、數字、引號或左括號開頭
    [GeneratedRegex(@"(?<=[.!?][""”’')]*)\s+(?=[""“‘'(]?[A-Z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex SentenceBoundary();

    [GeneratedRegex(@"(?<word>[A-Za-z.]+)\.[""”’')]*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingWord();

    /// <summary>英文字數（數字、縮寫、連字號詞各算一個字）。</summary>
    public static int CountWords(string text) => Word().Matches(text).Count;

    /// <summary>把一個段落切成句子；遇到 Mr.、U.S. 這類縮寫不切。</summary>
    public static IReadOnlyList<string> SplitSentences(string paragraph)
    {
        var pieces = SentenceBoundary().Split(paragraph.Trim());
        var sentences = new List<string>();
        foreach (var piece in pieces)
        {
            if (piece.Length == 0) continue;
            if (sentences.Count > 0 && EndsWithAbbreviation(sentences[^1]))
            {
                sentences[^1] = $"{sentences[^1]} {piece}";
            }
            else
            {
                sentences.Add(piece);
            }
        }
        return sentences;
    }

    private static bool EndsWithAbbreviation(string sentence)
    {
        var match = TrailingWord().Match(sentence);
        if (!match.Success) return false;
        var word = match.Groups["word"].Value;
        // 單一大寫字母加句點（例如人名縮寫 J. K. Rowling）也不算句尾
        return Abbreviations.Contains(word) || (word.Length == 1 && char.IsUpper(word[0]));
    }
}
