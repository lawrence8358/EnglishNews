using System.Text.RegularExpressions;

namespace EnglishNews.Core.Parsing;

/// <summary>討論題沿用 JCloze 答案陣列；題目保留原站亂序字詞，問號拆開供點選排列。</summary>
public static partial class DiscussionQuestionsParser
{
    [GeneratedRegex(@"^\s*\d+\.\s*", RegexOptions.CultureInvariant)]
    private static partial Regex QuestionNumber();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    public static ClozeExercise Parse(string html)
    {
        var parsed = HotPotatoesParser.ParseCloze(html);
        if (parsed.Gaps.Count != 20)
            throw new HotPotatoesParseException($"討論題應有 20 題，實際為 {parsed.Gaps.Count} 題");
        var questions = parsed.Gaps.Select(g =>
        {
            var prompt = Spaces().Replace(QuestionNumber().Replace(g.Before, "").Replace("?", " ? ").Trim(), " ");
            if (prompt.Length == 0) throw new HotPotatoesParseException($"討論題第 {g.Position + 1} 題沒有字詞");
            return new ClozeGap(g.Position, prompt, null, g.Answers);
        }).ToList();
        return new ClozeExercise([], questions, string.Empty);
    }
}
