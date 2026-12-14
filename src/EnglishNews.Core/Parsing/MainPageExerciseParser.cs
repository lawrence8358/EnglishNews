using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using EnglishNews.Core.Exercises;
using UglyToad.PdfPig;

namespace EnglishNews.Core.Parsing;

/// <summary>
/// 主課程頁練習的一題。<paramref name="Prompt"/> 是題目（配對題左欄、選擇題題幹、填空題這一格之前的課文），
/// <paramref name="Options"/> 是這一題自己的選項（選擇題、是非題；配對題的選項在練習層級），
/// <paramref name="Answers"/> 是可接受的答案（選項文字或填空內容；對應不到時為空，「此題沒有答案」）。
/// </summary>
public sealed record MainPageQuestion(int Position, string Prompt, IReadOnlyList<string> Options, IReadOnlyList<string> Answers);

/// <summary>
/// 主課程頁上的一種練習。配對題的右欄選項在 <paramref name="Bank"/>（依原站 a、b、c… 順序）；
/// 填空題最後一格之後的課文在 <paramref name="Ending"/>。
/// <paramref name="AnswerSource"/> 說明答案從哪裡來；<paramref name="Problems"/> 是對應不到答案的原因（給同步紀錄）。
/// </summary>
public sealed record MainPageExercise(
    ExerciseKind Kind,
    IReadOnlyList<string> Bank,
    IReadOnlyList<MainPageQuestion> Questions,
    string Ending,
    string AnswerSource,
    IReadOnlyList<string> Problems);

/// <summary>
/// 解析主課程頁上「答案不在頁面上」的練習，再和答案對應：
/// <list type="bullet">
/// <item>單字配對（Vocabulary 表）、是非題與同義字配對（<c>#before-reading-listening</c>）、
/// 閱讀選擇題（<c>#multiple-choice-quiz</c>）：答案在 PDF 約第 27 頁的 ANSWERS。</item>
/// <item>片語配對（<c>#before-reading-listening</c>）、聽力選擇題（<c>#listening-guess-the-answers</c>）、
/// 聽力填空（<c>#listening-fill-gaps</c>）：PDF 寫「ALL OTHER EXERCISES：自己對照課文」，
/// 所以由本課課文（主課程頁的 Level 3／6）推出答案，必須在課文中唯一對應才採用。</item>
/// </list>
/// 對應不到的題目答案留空（「此題沒有答案」），原因放進 <see cref="MainPageExercise.Problems"/>。
/// 主課程頁沒有某個區塊時，就沒有那一種練習。
/// </summary>
public static partial class MainPageExerciseParser
{
    /// <summary>答案來源：PDF 的 ANSWERS。</summary>
    public const string PdfSource = "PDF";

    /// <summary>答案來源：由本課課文推出。</summary>
    public const string ArticleSource = "課文";

    /// <summary>PDF 中 ANSWERS 頁的文字（字與字以空白相接）；找不到時回傳空字串。答案通常在最後一頁，所以從後面找起。</summary>
    public static string ReadPdfAnswers(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        for (var page = document.NumberOfPages; page > 0; page--)
        {
            var text = string.Join(" ", document.GetPage(page).GetWords().Select(w => w.Text));
            if (AnswersHeading().IsMatch(text)) return text;
        }
        return string.Empty;
    }

    /// <summary>
    /// 解析主課程頁的練習並對應答案。<paramref name="pdfAnswers"/> 是 <see cref="ReadPdfAnswers"/> 的結果；
    /// 為 null 表示 PDF 取不到（PDF 來源的練習照樣列出題目，但沒有答案）。
    /// </summary>
    public static IReadOnlyList<MainPageExercise> Parse(string html, string? pdfAnswers)
    {
        var document = new HtmlParser().ParseDocument(html);
        IReadOnlyList<string> article;
        try { article = ReadingParser.ParseLevelPage(html); }
        catch (ReadingParseException) { article = []; }
        var articleText = article.Select(Comparable).ToList();
        var pdf = pdfAnswers is null ? null : PdfAnswerKey.Parse(pdfAnswers);

        var result = new List<MainPageExercise>();
        void Add(MainPageExercise? exercise)
        {
            if (exercise is { Questions.Count: > 0 }) result.Add(exercise);
        }

        Add(VocabularyMatch(document, pdf));
        var before = document.GetElementById("before-reading-listening");
        if (before is not null)
        {
            var blocks = Blocks(before);
            Add(TrueFalse(blocks, pdf));
            Add(SynonymMatch(blocks, pdf));
            Add(PhraseMatch(blocks, articleText));
        }
        Add(ListeningChoice(document.GetElementById("listening-guess-the-answers"), articleText));
        Add(ListeningGap(document.GetElementById("listening-fill-gaps"), articleText));
        Add(ReadingQuiz(document.GetElementById("multiple-choice-quiz"), pdf));
        return result;
    }

    // ── PDF 來源 ─────────────────────────────────────────────

    private static MainPageExercise? VocabularyMatch(IDocument document, PdfAnswerKey? pdf)
    {
        var section = document.QuerySelectorAll("h3")
            .FirstOrDefault(h => Clean(h.TextContent).Equals("Vocabulary", StringComparison.OrdinalIgnoreCase))
            ?.Closest(".section");
        if (section is null) return null;

        var words = new List<(int Number, string Word)>();
        var definitions = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in section.QuerySelectorAll("tr"))
        {
            var cells = row.QuerySelectorAll("td");
            if (cells.Length != 4) continue;
            if (int.TryParse(Clean(cells[0].TextContent).TrimEnd('.'), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && Clean(cells[1].TextContent) is { Length: > 0 } word)
            {
                words.Add((number, word));
            }
            var letter = Clean(cells[2].TextContent).TrimEnd('.').ToLowerInvariant();
            if (letter is [>= 'a' and <= 'z'] && Clean(cells[3].TextContent) is { Length: > 0 } definition)
            {
                definitions[letter] = definition;
            }
        }
        if (words.Count == 0) return null;
        words = [.. words.DistinctBy(w => w.Number).OrderBy(w => w.Number)];
        return Matching(ExerciseKind.VocabularyMatch, "VOCABULARY", [.. words.Select(w => w.Word)],
            [.. definitions.Values], [.. definitions.Keys], pdf);
    }

    private static MainPageExercise? TrueFalse(IReadOnlyList<Block> blocks, PdfAnswerKey? pdf)
    {
        var block = blocks.FirstOrDefault(b => b.Heading.Contains("TRUE / FALSE", StringComparison.OrdinalIgnoreCase));
        if (block?.Element.QuerySelector("ol") is not { } list) return null;
        var statements = list.Children.Where(c => c.LocalName == "li")
            .Select(li => TrueFalseMark().Replace(Clean(li.TextContent), string.Empty).Trim())
            .ToList();
        if (statements.Count == 0) return null;

        var problems = new List<string>();
        var key = PdfSection(pdf, "TRUE / FALSE", ExerciseKind.TrueFalse, statements.Count, problems);
        var questions = statements.Select((s, i) =>
        {
            IReadOnlyList<string> answers = key is not null && key.TryGetValue(i + 1, out var mark)
                ? [mark == "t" ? "True" : "False"]
                : [];
            return new MainPageQuestion(i, s, ["True", "False"], answers);
        }).ToList();
        return new MainPageExercise(ExerciseKind.TrueFalse, [], questions, string.Empty, PdfSource, problems);
    }

    private static MainPageExercise? SynonymMatch(IReadOnlyList<Block> blocks, PdfAnswerKey? pdf)
    {
        var block = blocks.FirstOrDefault(b => b.Heading.Contains("SYNONYM MATCH", StringComparison.OrdinalIgnoreCase));
        if (block is null || block.Left.Count == 0 || block.Right.Count == 0) return null;
        return Matching(ExerciseKind.SynonymMatch, "SYNONYM MATCH", block.Left, block.Right, Letters(block.Right.Count), pdf);
    }

    private static MainPageExercise? ReadingQuiz(IElement? section, PdfAnswerKey? pdf)
    {
        if (section is null) return null;
        var parsed = ChoiceQuestions(section, QuizOption());
        if (parsed.Count == 0) return null;

        var problems = new List<string>();
        var key = PdfSection(pdf, "MULTIPLE CHOICE - QUIZ", ExerciseKind.ReadingQuiz, parsed.Count, problems);
        var questions = parsed.Select((q, i) =>
        {
            IReadOnlyList<string> answers = [];
            if (key is not null && key.TryGetValue(i + 1, out var letter))
            {
                var index = letter[0] - 'a';
                if (index < q.Options.Count) answers = [q.Options[index]];
                else problems.Add($"{Label(ExerciseKind.ReadingQuiz)}第 {i + 1} 題：PDF 的答案 {letter} 不在選項中");
            }
            return new MainPageQuestion(i, q.Prompt, q.Options, answers);
        }).ToList();
        return new MainPageExercise(ExerciseKind.ReadingQuiz, [], questions, string.Empty, PdfSource, problems);
    }

    /// <summary>配對題：左欄每一題從右欄選一個；PDF 的答案是右欄的字母。</summary>
    private static MainPageExercise Matching(
        ExerciseKind kind, string heading, IReadOnlyList<string> left, IReadOnlyList<string> right, IReadOnlyList<string> letters, PdfAnswerKey? pdf)
    {
        var problems = new List<string>();
        var key = PdfSection(pdf, heading, kind, left.Count, problems);
        var questions = left.Select((prompt, i) =>
        {
            IReadOnlyList<string> answers = [];
            if (key is not null && key.TryGetValue(i + 1, out var letter))
            {
                var index = letters.ToList().IndexOf(letter);
                if (index >= 0) answers = [right[index]];
                else problems.Add($"{Label(kind)}第 {i + 1} 題：PDF 的答案 {letter} 不在右欄選項中");
            }
            return new MainPageQuestion(i, prompt, [], answers);
        }).ToList();
        return new MainPageExercise(kind, right, questions, string.Empty, PdfSource, problems);
    }

    /// <summary>取出 PDF 某個答案區段（題號 → 小寫答案）；題數對不上或找不到時記下原因並回傳 null。</summary>
    private static IReadOnlyDictionary<int, string>? PdfSection(PdfAnswerKey? pdf, string heading, ExerciseKind kind, int count, List<string> problems)
    {
        if (pdf is null)
        {
            problems.Add($"{Label(kind)}：取不到 PDF，沒有答案");
            return null;
        }
        if (pdf.Section(heading) is not { } answers)
        {
            problems.Add($"{Label(kind)}：PDF 的 ANSWERS 找不到「{heading}」");
            return null;
        }
        if (answers.Count != count || Enumerable.Range(1, count).Any(n => !answers.ContainsKey(n)))
        {
            problems.Add($"{Label(kind)}：主課程頁有 {count} 題，PDF 的「{heading}」答案有 {answers.Count} 個，對不上");
            return null;
        }
        return answers;
    }

    // ── 由課文推出答案 ───────────────────────────────────────

    /// <summary>片語配對：左欄接上右欄後出現在課文中的就是答案（原站註明有時不只一個答案，全部收下）。</summary>
    private static MainPageExercise? PhraseMatch(IReadOnlyList<Block> blocks, IReadOnlyList<string> article)
    {
        var block = blocks.FirstOrDefault(b => b.Heading.Contains("PHRASE MATCH", StringComparison.OrdinalIgnoreCase));
        if (block is null || block.Left.Count == 0 || block.Right.Count == 0) return null;

        var problems = new List<string>();
        var questions = block.Left.Select((left, i) =>
        {
            var answers = block.Right
                .Where(right => Joins(left, right).Any(joined => Occurs(article, joined)))
                .ToList();
            if (answers.Count == 0) problems.Add($"{Label(ExerciseKind.PhraseMatch)}第 {i + 1} 題「{left}」：課文中找不到可以接上的片語");
            return new MainPageQuestion(i, left, [], answers);
        }).ToList();
        return new MainPageExercise(ExerciseKind.PhraseMatch, block.Right, questions, string.Empty, ArticleSource, problems);
    }

    /// <summary>聽力選擇題：題幹（去掉空格線）接上選項後出現在課文中的選項就是答案，必須只有一個。</summary>
    private static MainPageExercise? ListeningChoice(IElement? section, IReadOnlyList<string> article)
    {
        if (section is null) return null;
        var parsed = ChoiceQuestions(section, ListeningOption());
        if (parsed.Count == 0) return null;

        var problems = new List<string>();
        var questions = parsed.Select((q, i) =>
        {
            var stem = Blank().Replace(q.Prompt, " ").Trim();
            var matches = q.Options.Where(o => Occurs(article, $"{stem} {o}")).ToList();
            if (matches.Count != 1)
            {
                problems.Add($"{Label(ExerciseKind.ListeningChoice)}第 {i + 1} 題："
                    + (matches.Count == 0 ? "課文中找不到符合的選項" : "課文中有不只一個選項符合"));
            }
            return new MainPageQuestion(i, q.Prompt, q.Options, matches.Count == 1 ? matches : []);
        }).ToList();
        return new MainPageExercise(ExerciseKind.ListeningChoice, [], questions, string.Empty, ArticleSource, problems);
    }

    /// <summary>
    /// 聽力填空：每一格以前後的字在課文中定位，中間的字就是答案；必須在課文中唯一對應。
    /// 題目文字依填空題慣例：每一格之前的課文放在該題，最後一格之後的放在 <see cref="MainPageExercise.Ending"/>，分段以 <c>\n\n</c> 表示。
    /// </summary>
    private static MainPageExercise? ListeningGap(IElement? section, IReadOnlyList<string> article)
    {
        if (section is null) return null;
        var paragraphs = section.QuerySelectorAll("p").Select(p => Clean(p.TextContent)).Where(t => t.Length > 0).ToList();

        var gaps = new List<(string Before, string After)>();
        var prompts = new List<string>();
        var pending = new StringBuilder();
        for (var p = 0; p < paragraphs.Count; p++)
        {
            if (p > 0) pending.Append("\n\n");
            // Split 帶捕捉群組：文字、題號、文字、題號…；第 k 格在第 k 段與第 k+1 段文字之間
            var texts = GapMark().Split(paragraphs[p]).Where((_, i) => i % 2 == 0).ToList();
            for (var j = 0; j < texts.Count; j++)
            {
                pending.Append(texts[j]);
                if (j == texts.Count - 1) break;
                gaps.Add((texts[j], texts[j + 1]));
                prompts.Add(pending.ToString());
                pending.Clear();
            }
        }
        if (gaps.Count == 0) return null;

        var problems = new List<string>();
        var questions = gaps.Select((g, i) =>
        {
            var answer = FindGap(article, g.Before, g.After);
            if (answer is null) problems.Add($"{Label(ExerciseKind.ListeningGap)}第 {i + 1} 格：在課文中對不到這一格");
            return new MainPageQuestion(i, NormalizePrompt(prompts[i]), [], answer is null ? [] : [answer]);
        }).ToList();
        return new MainPageExercise(ExerciseKind.ListeningGap, [], questions, NormalizePrompt(pending.ToString()).TrimEnd(), ArticleSource, problems);
    }

    /// <summary>以這一格前面最多 6 個字、後面最多 4 個字在課文中定位，回傳中間的字（保留課文原本的大小寫）。</summary>
    private static string? FindGap(IReadOnlyList<string> article, string before, string after)
    {
        var tail = Comparable(before).Split(' ', StringSplitOptions.RemoveEmptyEntries).TakeLast(6).ToList();
        var head = Comparable(after).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4).ToList();
        if (tail.Count == 0 && head.Count == 0) return null;

        var pattern = new StringBuilder();
        pattern.Append(tail.Count == 0 ? "^" : "(?<![\\p{L}\\p{N}])" + string.Join("\\s+", tail.Select(Regex.Escape)) + "\\s*");
        pattern.Append("(?<a>[^.!?]+?)");
        pattern.Append(head.Count == 0 ? "\\s*$" : "\\s*" + string.Join("\\s+", head.Select(Regex.Escape)) + (char.IsLetterOrDigit(head[^1][^1]) ? "(?![\\p{L}\\p{N}])" : string.Empty));
        var regex = new Regex(pattern.ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        var found = article.SelectMany(p => regex.Matches(p).Select(m => m.Groups["a"].Value.Trim(' ', ',')))
            .Where(a => a.Length is > 0 and <= ExerciseRules.ResponseMaxLength)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return found.Count == 1 ? found[0] : null;
    }

    // ── 共用 ────────────────────────────────────────────────

    /// <summary><c>#before-reading-listening</c> 裡的小題：標題（h4）與其後的內容、配對題的左右欄。</summary>
    private sealed record Block(string Heading, IElement Element, List<string> Left, List<string> Right);

    private static List<Block> Blocks(IElement section)
    {
        var blocks = new List<Block>();
        foreach (var container in section.QuerySelectorAll(".content-container"))
        {
            if (container.QuerySelector("h4") is { } h4)
            {
                blocks.Add(new Block(Clean(h4.TextContent), container, [], []));
                continue;
            }
            if (blocks.Count == 0) continue;
            var items = container.QuerySelectorAll("li").Select(li => Clean(li.TextContent)).Where(t => t.Length > 0);
            if (container.ClassList.Contains("col-2-1")) blocks[^1].Left.AddRange(items);
            else if (container.ClassList.Contains("col-2-2")) blocks[^1].Right.AddRange(items);
        }
        return blocks;
    }

    /// <summary>選擇題的題目與選項：段落以 <c>&lt;br&gt;</c> 分行，<c>1)</c> 開頭是題幹，選項以 <c>a.</c> 或 <c>a)</c> 開頭。</summary>
    private static List<(string Prompt, List<string> Options)> ChoiceQuestions(IElement section, Regex option)
    {
        var questions = new List<(string Prompt, List<string> Options)>();
        // 題目分在左右兩欄（.content-container），最後一題有時落在段落之外，所以讀整個區塊的文字
        foreach (var column in section.QuerySelectorAll(".content-container").Where(c => !c.ClassList.Contains("section-header")))
        {
            foreach (var line in Lines(column))
            {
                if (QuestionStart().Match(line) is { Success: true } q)
                {
                    questions.Add((q.Groups["text"].Value.Trim(), []));
                }
                else if (option.Match(line) is { Success: true } o && questions.Count > 0)
                {
                    questions[^1].Options.Add(o.Groups["text"].Value.Trim());
                }
            }
        }
        return [.. questions.Where(q => q.Options.Count >= 2)];
    }

    /// <summary>元素裡的文字依 <c>&lt;br&gt;</c> 與區塊元素分行（原始碼裡的換行只是空白）。</summary>
    private static IEnumerable<string> Lines(IElement element)
    {
        var text = new StringBuilder();
        Walk(element, text);
        return text.ToString().Split('\n').Select(Clean).Where(l => l.Length > 0);

        static void Walk(INode node, StringBuilder text)
        {
            foreach (var child in node.ChildNodes)
            {
                switch (child)
                {
                    case IText t:
                        text.Append(t.Data.Replace('\r', ' ').Replace('\n', ' '));
                        break;
                    case IHtmlBreakRowElement:
                        text.Append('\n');
                        break;
                    case IElement { LocalName: "script" or "style" }:
                        break;
                    case IElement e:
                        var block = e.LocalName is "p" or "div" or "li";
                        if (block) text.Append('\n');
                        Walk(e, text);
                        if (block) text.Append('\n');
                        break;
                }
            }
        }
    }

    private static IReadOnlyList<string> Letters(int count) => [.. Enumerable.Range(0, count).Select(i => ((char)('a' + i)).ToString())];

    /// <summary>左欄接右欄的寫法：一般以空白相接；左欄以連字號結尾時直接相接（例如 <c>sought-</c> ＋ <c>after location</c>）。</summary>
    private static IEnumerable<string> Joins(string left, string right)
    {
        yield return $"{left} {right}";
        if (left.EndsWith('-')) yield return left + right;
    }

    private static bool Occurs(IReadOnlyList<string> article, string phrase)
    {
        // 引號不影響是否接得上（例如虛構課文是 wrote: "Please water the moonflowers"）
        var words = Comparable(phrase).Replace("\"", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return false;
        var regex = new Regex("(?<![\\p{L}\\p{N}])" + string.Join("[\\s\"]+", words.Select(Regex.Escape)) + "(?![\\p{L}\\p{N}])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        return article.Any(p => regex.IsMatch(p));
    }

    /// <summary>比對用的文字（比對時不分大小寫）：彎引號改直引號、各種破折號改連字號、連續空白合成一個。</summary>
    private static string Comparable(string text) => Clean(text
        .Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"')
        .Replace('–', '-').Replace('—', '-'));

    /// <summary>題目文字：每段連續空白合成一個（保留前後的空白，讓文字和空格的距離與原文一致），分段以 <c>\n\n</c> 表示。</summary>
    private static string NormalizePrompt(string text) =>
        string.Join("\n\n", text.Split("\n\n").Select(t => Whitespace().Replace(t, " "))).Trim('\n');

    private static string Clean(string text) => Whitespace().Replace(text, " ").Trim();

    private static string Label(ExerciseKind kind) => kind switch
    {
        ExerciseKind.VocabularyMatch => "單字配對",
        ExerciseKind.SynonymMatch => "同義字配對",
        ExerciseKind.PhraseMatch => "片語配對",
        ExerciseKind.TrueFalse => "是非題",
        ExerciseKind.ReadingQuiz => "閱讀選擇題",
        ExerciseKind.ListeningChoice => "聽力選擇題",
        ExerciseKind.ListeningGap => "聽力填空",
        _ => kind.ToString(),
    };

    [GeneratedRegex(@"[\s ]+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\bANSWERS\b", RegexOptions.CultureInvariant)]
    private static partial Regex AnswersHeading();

    [GeneratedRegex(@"\s*T\s*/\s*F\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrueFalseMark();

    [GeneratedRegex(@"^(?<n>\d+)\)\s*(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex QuestionStart();

    [GeneratedRegex(@"^(?<l>[a-d])\.\s+(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ListeningOption();

    [GeneratedRegex(@"^(?<l>[a-d])\)\s*(?<text>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex QuizOption();

    [GeneratedRegex(@"_{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Blank();

    [GeneratedRegex(@"\((\d+)\)\s*_{3,}", RegexOptions.CultureInvariant)]
    private static partial Regex GapMark();
}

/// <summary>
/// PDF ANSWERS 頁的答案區段。每個區段是「標題 (p.N)」之後的一串「題號 答案」：
/// 配對與選擇題是 <c>1. c</c>，是非題是 <c>1F</c>。答案一律轉小寫。
/// </summary>
internal sealed partial class PdfAnswerKey
{
    private readonly string _text;

    private PdfAnswerKey(string text) => _text = text;

    public static PdfAnswerKey Parse(string text) => new(Regex.Replace(text, @"\s+", " "));

    /// <summary>某個區段的答案（題號 → 答案）；找不到區段、或題號重複時回傳 null。</summary>
    public IReadOnlyDictionary<int, string>? Section(string heading)
    {
        var start = new Regex(Regex.Escape(heading).Replace("\\ ", "\\s*") + @"\s*\(p\.?\s*\d+\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Match(_text);
        if (!start.Success) return null;

        var answers = new Dictionary<int, string>();
        var rest = _text[(start.Index + start.Length)..];
        // 依序讀「題號 答案」，遇到不是答案的字（下一個標題）就停
        foreach (Match m in Pair().Matches(rest))
        {
            var number = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (!answers.TryAdd(number, m.Groups["a"].Value.ToLowerInvariant())) return null;
        }
        return answers;
    }

    [GeneratedRegex(@"\G\s*(?<n>\d{1,2})\s*\.?\s*(?<a>[a-zA-Z])(?![\p{L}\p{N}.])", RegexOptions.CultureInvariant)]
    private static partial Regex Pair();
}
