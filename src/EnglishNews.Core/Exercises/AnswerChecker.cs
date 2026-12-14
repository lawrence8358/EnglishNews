using System.Text;
using System.Text.RegularExpressions;

namespace EnglishNews.Core.Exercises;

/// <summary>
/// 一題的批改結果。<see cref="Correct"/> 為 null 表示此題沒有答案，不算對也不算錯。
/// 整句作答的題型（聽寫、去掉字母還原）另有逐字的 <see cref="Marks"/>，標出對的字與錯字的位置；其他題型為 null。
/// </summary>
public sealed record QuestionVerdict(int Position, string Response, bool? Correct, IReadOnlyList<string> Answers, IReadOnlyList<WordMark>? Marks = null);

/// <summary>
/// 答案批改：依練習種類比對作答與標準答案，回傳每題對錯與正確答案。
/// 填空題（動詞時態、冠詞、介系詞、聽音拼字）的正規化規則：不分大小寫、去掉前後空白、連續空白視為一個、彎引號視為直引號；
/// 重組句子同樣不分大小寫（原站會把句首字詞改成小寫出題，答案卻是大寫開頭），並忽略標點前的空白（<c>minister .</c> 與 <c>minister.</c> 相同）；
/// 標準答案有多個時符合任何一個就算對。
/// 整句作答（聽寫、去掉字母還原）逐字比對，忽略標點與大小寫，見 <see cref="SentenceText"/>。
/// 配對、是非與選擇題的作答是選項文字，用填空題的規則比對；
/// 聽力填空另外忽略標點（聽到的內容不含標點，只保留字中的撇號與連字號）。
/// </summary>
public static partial class AnswerChecker
{
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    /// <summary>標點：字中的撇號與連字號以外的標點都去掉。</summary>
    [GeneratedRegex(@"(?!(?<=\p{L})['-](?=\p{L}))\p{P}", RegexOptions.CultureInvariant)]
    private static partial Regex Punctuation();

    public static QuestionVerdict Check(ExerciseKind kind, int position, IReadOnlyList<string> answers, string? response)
    {
        var given = response ?? string.Empty;
        if (answers.Count == 0) return new QuestionVerdict(position, given, null, answers);
        if (ExerciseKinds.IsSentence(kind))
        {
            return new QuestionVerdict(position, given, SentenceText.Matches(answers[0], given), answers, SentenceText.Compare(answers[0], given));
        }
        var normalized = Normalize(kind, given);
        var correct = normalized.Length > 0 && answers.Any(a => Normalize(kind, a) == normalized);
        return new QuestionVerdict(position, given, correct, answers);
    }

    [GeneratedRegex(@"\s+(?=[.,!?;:])", RegexOptions.CultureInvariant)]
    private static partial Regex SpaceBeforePunctuation();

    private static string Normalize(ExerciseKind kind, string text) => kind switch
    {
        ExerciseKind.DiscussionQuestions => Normalize(ExerciseKind.VerbTense, text).Replace(" ?", "?"),
        ExerciseKind.VerbTense or ExerciseKind.WordPairs or ExerciseKind.ParagraphChoiceA or ExerciseKind.ParagraphChoiceB or ExerciseKind.Spelling
            or ExerciseKind.Articles or ExerciseKind.Prepositions
            or ExerciseKind.VocabularyMatch or ExerciseKind.SynonymMatch or ExerciseKind.PhraseMatch
            or ExerciseKind.TrueFalse or ExerciseKind.ReadingQuiz or ExerciseKind.ListeningChoice => Basic(text),
        ExerciseKind.Jumble => SpaceBeforePunctuation().Replace(Basic(text), string.Empty),
        ExerciseKind.ListeningGap => Whitespace().Replace(Punctuation().Replace(Basic(text), " "), " ").Trim(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static string Basic(string text) => Whitespace().Replace(text.Trim(), " ")
        .Replace('’', '\'').Replace('‘', '\'')
        .Normalize(NormalizationForm.FormC)
        .ToLowerInvariant();
}

/// <summary>作答的限制。</summary>
public static class ExerciseRules
{
    /// <summary>每一題作答的最大長度（字元）：夠放下最長的整句（聽寫、去掉字母還原的句子可到 300 字左右）。</summary>
    public const int ResponseMaxLength = 600;
}
