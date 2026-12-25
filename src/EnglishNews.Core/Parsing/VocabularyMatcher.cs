using System.Text.RegularExpressions;

namespace EnglishNews.Core.Parsing;

/// <summary>課文中標出的一個本課單字：<see cref="Start"/>（含）到 <see cref="End"/>（不含）是句子內的字元位置。</summary>
/// <param name="Word">對應的單字表條目（與單字表的 <c>Word</c> 相同），前端用它查意思、加入單字卡。</param>
public sealed record VocabularyMark(int Start, int End, string Word);

/// <summary>課文的一個句子，與其中標出的本課單字；沒有單字資料時 <see cref="Marks"/> 是空的。</summary>
public sealed record MarkedSentence(string Text, IReadOnlyList<VocabularyMark> Marks);

/// <summary>
/// 在課文句子裡找出本課單字表的字（含常見詞形變化）。只比對單字表給的字，不接外部字典，也不做真正的詞性分析，
/// 所以規則刻意簡單、可預期：
/// <list type="number">
/// <item>不分大小寫，只看字母與數字組成的字；連字號、撇號、空白都當作分隔（<c>long-term</c> 與 <c>long term</c> 等價，所有格 <c>Mira's</c> 的 <c>s</c> 單獨一字，不影響 <c>Mira</c>）。</item>
/// <item>片語（例如 <c>heads of state</c>）要連續的字都符合才標示，且每個字各自可以有詞形變化；片語與單字重疊時，標較長的片語。</item>
/// <item>單字表常列變化後的形式（<c>topped</c>、<c>ranked</c>、<c>opting</c>），而較簡單的難度課文用原形（<c>top</c>、<c>rank</c>、<c>opt</c>），
/// 所以單字表的字先還原成可能的原形（去掉 <c>-ing</c>、<c>-ed</c>、複數／第三人稱 <c>-s</c>、<c>-ies</c>、<c>-ied</c>，並處理結尾字母重複與 <c>-e</c>），
/// 再從這些原形產生變化形（<c>-s</c>／<c>-es</c>／<c>-ies</c>、<c>-ed</c>／<c>-d</c>／<c>-ied</c>、<c>-ing</c>，含結尾字母重複與去 <c>e</c>）。</item>
/// <item>常見不規則動詞（<c>go／went／gone</c> 等）整組互通。</item>
/// <item>兩個字母以下的字只比對完全相同的字，避免 <c>a</c> 配到 <c>as</c>；單字表的字只有結尾是 <c>s</c> 且長度至少 5 個字母時才還原複數（所以 <c>news</c> 不會標到 <c>new</c>）。</item>
/// </list>
/// 還原出的原形不查字典，所以偶爾會產生不是字的候選（例如 <c>revealed</c> 的 <c>reveale</c>），它們不會出現在課文裡，不影響結果。
/// </summary>
public sealed partial class VocabularyMatcher
{
    private sealed record Entry(string Word, string[][] TokenForms);

    private readonly List<Entry> _entries = [];

    public VocabularyMatcher(IEnumerable<string> words)
    {
        foreach (var word in words)
        {
            var tokens = Tokens(word).Select(t => t.Text).ToArray();
            if (tokens.Length == 0) continue;
            _entries.Add(new Entry(word, tokens.Select(t => Forms(t).ToArray()).ToArray()));
        }
    }

    /// <summary>找出句子中的單字，結果依出現位置排序且不重疊。</summary>
    public IReadOnlyList<VocabularyMark> Find(string sentence)
    {
        if (_entries.Count == 0) return [];
        var tokens = Tokens(sentence);
        var candidates = new List<(int First, int Count, int Entry)>();
        for (var entry = 0; entry < _entries.Count; entry++)
        {
            var forms = _entries[entry].TokenForms;
            for (var first = 0; first + forms.Length <= tokens.Count; first++)
            {
                var matched = true;
                for (var k = 0; k < forms.Length && matched; k++) matched = forms[k].Contains(tokens[first + k].Text);
                if (matched) candidates.Add((first, forms.Length, entry));
            }
        }

        // 較長的片語優先；一樣長時先出現、單字表較前面的優先。已被選中的字不再重複標示。
        var taken = new bool[tokens.Count];
        var marks = new List<VocabularyMark>();
        foreach (var (first, count, entry) in candidates.OrderByDescending(c => c.Count).ThenBy(c => c.First).ThenBy(c => c.Entry))
        {
            if (Enumerable.Range(first, count).Any(i => taken[i])) continue;
            for (var i = first; i < first + count; i++) taken[i] = true;
            marks.Add(new VocabularyMark(tokens[first].Start, tokens[first + count - 1].End, _entries[entry].Word));
        }
        return [.. marks.OrderBy(m => m.Start)];
    }

    private readonly record struct Token(string Text, int Start, int End);

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex WordPattern();

    private static List<Token> Tokens(string text) =>
        [.. WordPattern().Matches(text).Select(m => new Token(m.Value.ToLowerInvariant(), m.Index, m.Index + m.Length))];

    // ── 詞形變化 ─────────────────────────────────────────

    private static HashSet<string> Forms(string token)
    {
        var forms = new HashSet<string> { token };
        foreach (var group in IrregularGroups.Where(g => g.Contains(token))) forms.UnionWith(group);
        if (token.Length < 3) return forms; // 太短的字只比對原樣（與不規則動詞組），不產生規則變化

        foreach (var root in Roots(token))
        {
            forms.Add(root);
            if (root.Length < 3) continue;
            foreach (var group in IrregularGroups.Where(g => g.Contains(root))) forms.UnionWith(group);
            forms.UnionWith(Inflect(root));
        }
        return forms;
    }

    /// <summary>單字表的字可能已經是變化形：還原成可能的原形（含字本身）。</summary>
    private static IEnumerable<string> Roots(string token)
    {
        yield return token;
        if (token.Length > 5 && token.EndsWith("ing", StringComparison.Ordinal))
        {
            var stem = token[..^3];
            yield return stem;
            yield return stem + "e";
            if (Doubled(stem)) yield return stem[..^1];
            if (stem.EndsWith('y')) yield return stem[..^1] + "ie"; // dying → die
        }
        if (token.Length > 4 && token.EndsWith("ed", StringComparison.Ordinal))
        {
            var stem = token[..^2];
            yield return stem;
            yield return stem + "e";
            if (Doubled(stem)) yield return stem[..^1]; // topped → top
            if (stem.EndsWith('i')) yield return stem[..^1] + "y"; // carried → carry
        }
        if (token.Length >= 5 && token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal)
            && !token.EndsWith("us", StringComparison.Ordinal) && !token.EndsWith("is", StringComparison.Ordinal))
        {
            yield return token[..^1];
            if (token.EndsWith("es", StringComparison.Ordinal)) yield return token[..^2];
            if (token.EndsWith("ies", StringComparison.Ordinal)) yield return token[..^3] + "y";
        }
    }

    private static IEnumerable<string> Inflect(string root)
    {
        // -s／-es／-ies
        if (root.EndsWith('y') && root.Length > 1 && IsConsonant(root[^2])) yield return root[..^1] + "ies";
        else yield return root + "s";
        if (root.EndsWith("s", StringComparison.Ordinal) || root.EndsWith("x", StringComparison.Ordinal) || root.EndsWith("z", StringComparison.Ordinal)
            || root.EndsWith("ch", StringComparison.Ordinal) || root.EndsWith("sh", StringComparison.Ordinal) || root.EndsWith('o'))
        {
            yield return root + "es";
        }

        // -ed／-d／-ied
        if (root.EndsWith('e')) yield return root + "d";
        else if (root.EndsWith('y') && root.Length > 1 && IsConsonant(root[^2])) yield return root[..^1] + "ied";
        else yield return root + "ed";

        // -ing
        if (root.EndsWith("ie", StringComparison.Ordinal)) yield return root[..^2] + "ying";
        else if (root.EndsWith('e') && !root.EndsWith("ee", StringComparison.Ordinal) && !root.EndsWith("ye", StringComparison.Ordinal) && !root.EndsWith("oe", StringComparison.Ordinal)) yield return root[..^1] + "ing";
        else yield return root + "ing";

        // 結尾「子音＋母音＋子音」的字，變化時重複最後的字母（plan → planned／planning；w、x、y 結尾不重複）
        if (root.Length >= 3 && IsConsonant(root[^1]) && !"wxy".Contains(root[^1]) && !IsConsonant(root[^2]) && IsConsonant(root[^3]))
        {
            yield return root + root[^1] + "ed";
            yield return root + root[^1] + "ing";
        }
    }

    private static bool Doubled(string stem) =>
        stem.Length >= 3 && stem[^1] == stem[^2] && IsConsonant(stem[^1]) && !"lsz".Contains(stem[^1]);

    private static bool IsConsonant(char c) => char.IsLetter(c) && !"aeiou".Contains(c);

    /// <summary>常見不規則動詞，每組的所有形式互通。</summary>
    private static readonly string[][] IrregularGroups =
    [
        ["be", "am", "is", "are", "was", "were", "been", "being"],
        ["have", "has", "had", "having"],
        ["do", "does", "did", "done", "doing"],
        ["go", "goes", "went", "gone", "going"],
        ["get", "gets", "got", "gotten", "getting"],
        ["make", "makes", "made", "making"],
        ["take", "takes", "took", "taken", "taking"],
        ["come", "comes", "came", "coming"],
        ["see", "sees", "saw", "seen", "seeing"],
        ["know", "knows", "knew", "known", "knowing"],
        ["give", "gives", "gave", "given", "giving"],
        ["find", "finds", "found", "finding"],
        ["think", "thinks", "thought", "thinking"],
        ["tell", "tells", "told", "telling"],
        ["become", "becomes", "became", "becoming"],
        ["leave", "leaves", "left", "leaving"],
        ["feel", "feels", "felt", "feeling"],
        ["bring", "brings", "brought", "bringing"],
        ["begin", "begins", "began", "begun", "beginning"],
        ["keep", "keeps", "kept", "keeping"],
        ["hold", "holds", "held", "holding"],
        ["write", "writes", "wrote", "written", "writing"],
        ["stand", "stands", "stood", "standing"],
        ["hear", "hears", "heard", "hearing"],
        ["let", "lets", "letting"],
        ["mean", "means", "meant", "meaning"],
        ["set", "sets", "setting"],
        ["meet", "meets", "met", "meeting"],
        ["run", "runs", "ran", "running"],
        ["pay", "pays", "paid", "paying"],
        ["sit", "sits", "sat", "sitting"],
        ["speak", "speaks", "spoke", "spoken", "speaking"],
        ["lead", "leads", "led", "leading"],
        ["grow", "grows", "grew", "grown", "growing"],
        ["lose", "loses", "lost", "losing"],
        ["fall", "falls", "fell", "fallen", "falling"],
        ["send", "sends", "sent", "sending"],
        ["build", "builds", "built", "building"],
        ["understand", "understands", "understood", "understanding"],
        ["draw", "draws", "drew", "drawn", "drawing"],
        ["break", "breaks", "broke", "broken", "breaking"],
        ["spend", "spends", "spent", "spending"],
        ["cut", "cuts", "cutting"],
        ["rise", "rises", "rose", "risen", "rising"],
        ["drive", "drives", "drove", "driven", "driving"],
        ["buy", "buys", "bought", "buying"],
        ["wear", "wears", "wore", "worn", "wearing"],
        ["choose", "chooses", "chose", "chosen", "choosing"],
        ["seek", "seeks", "sought", "seeking"],
        ["throw", "throws", "threw", "thrown", "throwing"],
        ["catch", "catches", "caught", "catching"],
        ["deal", "deals", "dealt", "dealing"],
        ["win", "wins", "won", "winning"],
        ["teach", "teaches", "taught", "teaching"],
        ["sell", "sells", "sold", "selling"],
        ["eat", "eats", "ate", "eaten", "eating"],
        ["fly", "flies", "flew", "flown", "flying"],
        ["forget", "forgets", "forgot", "forgotten", "forgetting"],
        ["hide", "hides", "hid", "hidden", "hiding"],
        ["lay", "lays", "laid", "laying"],
        ["lie", "lies", "lay", "lain", "lying"],
        ["shoot", "shoots", "shot", "shooting"],
        ["steal", "steals", "stole", "stolen", "stealing"],
        ["swim", "swims", "swam", "swum", "swimming"],
        ["sing", "sings", "sang", "sung", "singing"],
        ["ride", "rides", "rode", "ridden", "riding"],
        ["shake", "shakes", "shook", "shaken", "shaking"],
        ["hit", "hits", "hitting"],
        ["put", "puts", "putting"],
        ["read", "reads", "reading"],
        ["say", "says", "said", "saying"],
    ];
}
