using System.Globalization;
using System.Text;

namespace EnglishNews.Core.Exercises;

/// <summary>逐字比對的標示：<c>correct</c> 對、<c>wrong</c> 拼錯或用錯字（<see cref="Expected"/> 是該有的字）、<c>missing</c> 漏寫、<c>extra</c> 多寫。</summary>
public sealed record WordMark(string Status, string Text, string? Expected)
{
    public const string Correct = "correct";
    public const string Wrong = "wrong";
    public const string Missing = "missing";
    public const string Extra = "extra";
}

/// <summary>提示：第 <see cref="Level"/> 級（共 <see cref="MaxLevel"/> 級）。</summary>
public sealed record SentenceHint(int Level, int MaxLevel, string Text);

/// <summary>
/// 整句作答（聽寫、去掉字母還原）的文字規則：
/// <list type="bullet">
/// <item>比對「字」，不比對標點與大小寫：標點全部忽略（包括撇號，<c>world's</c> 與 <c>worlds</c> 相同），
/// 連字號與破折號視為字與字的分隔（<c>highest-ranked</c> 與 <c>highest ranked</c> 相同），<c>4,901</c> 與 <c>4901</c> 相同。</item>
/// <item>錯字位置以最長共同子序列對齊：對的字標 correct，同一段落差裡的字依序配成 wrong（拼錯），多的是 extra、少的是 missing。</item>
/// <item>提示依級數逐步顯示：第 N 級每個字露出前 N 個字母，其餘以底線表示，到最長的字長就是完整句子。</item>
/// </list>
/// </summary>
public static class SentenceText
{
    /// <summary>把一段文字切成比對用的字：原樣（去掉兩側標點）與正規化後（小寫）。</summary>
    public static IReadOnlyList<(string Text, string Key)> Words(string? text)
    {
        var result = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        var piece = new StringBuilder();
        void Flush()
        {
            if (piece.Length == 0) return;
            var shown = piece.ToString().Trim('\'');
            piece.Clear();
            // 縮寫與所有格的撇號也是標點：world's 與 worlds 視為同一個字
            var key = shown.Replace("'", string.Empty).ToLowerInvariant();
            if (key.Length == 0) return;
            result.Add((shown, key));
        }

        foreach (var raw in text.Normalize(NormalizationForm.FormC))
        {
            var c = raw is '’' or '‘' or '′' ? '\'' : raw;
            if (char.IsLetterOrDigit(c) || c == '\'') piece.Append(c);
            else if (char.IsWhiteSpace(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.DashPunctuation) Flush();
            else if (c is ',' or '.' && piece.Length > 0 && char.IsDigit(piece[^1])) continue; // 4,901、3.5 的千分位與小數點：併進數字
            // 其餘標點與符號直接略過，不切字（$202 → 202）
        }
        Flush();
        return result;
    }

    /// <summary>逐字比對作答與標準答案，回傳要顯示的標示（依作答的順序，漏寫的字插在該有的位置）。</summary>
    public static IReadOnlyList<WordMark> Compare(string answer, string? response)
    {
        var expected = Words(answer);
        var given = Words(response);
        var m = expected.Count;
        var n = given.Count;

        // 最長共同子序列：lcs[i, j] = expected[i..] 與 given[j..] 的最長共同長度
        var lcs = new int[m + 1, n + 1];
        for (var i = m - 1; i >= 0; i--)
        {
            for (var j = n - 1; j >= 0; j--)
            {
                lcs[i, j] = expected[i].Key == given[j].Key ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var marks = new List<WordMark>();
        var missing = new List<string>();
        var extra = new List<string>();
        void FlushGap()
        {
            // 同一段落差裡的字依序配對：拼錯；多出來的是多寫或漏寫
            var pairs = Math.Min(missing.Count, extra.Count);
            for (var k = 0; k < pairs; k++) marks.Add(new WordMark(WordMark.Wrong, extra[k], missing[k]));
            for (var k = pairs; k < extra.Count; k++) marks.Add(new WordMark(WordMark.Extra, extra[k], null));
            for (var k = pairs; k < missing.Count; k++) marks.Add(new WordMark(WordMark.Missing, string.Empty, missing[k]));
            missing.Clear();
            extra.Clear();
        }

        int a = 0, b = 0;
        while (a < m || b < n)
        {
            if (a < m && b < n && expected[a].Key == given[b].Key)
            {
                FlushGap();
                marks.Add(new WordMark(WordMark.Correct, given[b].Text, null));
                a++;
                b++;
            }
            else if (b < n && (a == m || lcs[a, b + 1] >= lcs[a + 1, b]))
            {
                extra.Add(given[b++].Text);
            }
            else
            {
                missing.Add(expected[a++].Text);
            }
        }
        FlushGap();
        return marks;
    }

    /// <summary>作答與標準答案逐字完全相同（忽略標點與大小寫）；沒有作答一律算錯。</summary>
    public static bool Matches(string answer, string? response)
    {
        var given = Words(response);
        return given.Count > 0 && given.Select(w => w.Key).SequenceEqual(Words(answer).Select(w => w.Key));
    }

    /// <summary>把每個字母與數字換成 <c>*</c>，標點與空白保留：去掉字母還原題顯示給作答的人看的樣子。</summary>
    public static string Mask(string text) =>
        string.Create(text.Length, text, (span, source) =>
        {
            for (var i = 0; i < source.Length; i++) span[i] = char.IsLetterOrDigit(source[i]) ? '*' : source[i];
        });

    /// <summary>
    /// 提示：每個字露出前 <paramref name="level"/> 個字母，其餘以 <c>_</c> 表示，標點與空白照原樣。
    /// 級數限制在 1 到 <see cref="SentenceHint.MaxLevel"/>（最長的字長，此時就是完整答案）。
    /// </summary>
    public static SentenceHint Hint(string answer, int level)
    {
        var max = 1;
        var run = 0;
        foreach (var c in answer)
        {
            run = char.IsLetterOrDigit(c) ? run + 1 : 0;
            max = Math.Max(max, run);
        }
        level = Math.Clamp(level, 1, max);

        var text = new StringBuilder(answer.Length);
        run = 0;
        foreach (var c in answer)
        {
            if (char.IsLetterOrDigit(c))
            {
                run++;
                text.Append(run <= level ? c : '_');
            }
            else
            {
                run = 0;
                text.Append(c);
            }
        }
        return new SentenceHint(level, max, text.ToString());
    }
}
