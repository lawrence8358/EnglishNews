using System.Globalization;
using System.Text.RegularExpressions;
using EnglishNews.Core.Media;

namespace EnglishNews.Core.Lessons;

/// <summary>課程的難度類別：Easier 為 Level 0–3，Harder 為 Level 4–6。</summary>
public enum Difficulty
{
    Easier,
    Harder,
}

/// <summary>
/// 一課主課程頁的網址：<c>/YYMM/YYMMDD-slug.html</c>。
/// 主課程頁（無後綴）在 Easier 課是 Level 3，在 Harder 課是 Level 6。
/// </summary>
public sealed record LessonKey(DateOnly Date, string Slug)
{
    /// <summary>網址中的檔名主體，例如 <c>261210-cloudberry-garden</c>。</summary>
    public string BaseName => $"{Date.ToString("yyMMdd", CultureInfo.InvariantCulture)}-{Slug}";

    /// <summary>月份資料夾，例如 <c>2612</c>。</summary>
    public string Folder => Date.ToString("yyMM", CultureInfo.InvariantCulture);

    /// <summary>主課程頁的相對路徑，例如 <c>2612/261210-cloudberry-garden.html</c>。</summary>
    public string MainPagePath => $"{Folder}/{BaseName}.html";
}

/// <summary>
/// 課程網址規則：由網址辨識課程、由各難度頁的網址後綴判斷 Easier／Harder 與 Level。
/// <list type="bullet">
/// <item>Easier 課：<c>-0</c>、<c>-1</c>、<c>-2</c> 為 Level 0/1/2，無後綴為 Level 3。</item>
/// <item>Harder 課：<c>-4</c>、<c>-5</c> 為 Level 4/5，無後綴為 Level 6。</item>
/// </list>
/// </summary>
public static partial class LessonUrlScheme
{
    private static readonly string[] OriginHosts = ["breakingnewsenglish.com", "www.breakingnewsenglish.com"];

    /// <summary>有後綴的難度與對應的類別（Level 3、6 沒有後綴）。</summary>
    private static readonly IReadOnlyDictionary<int, Difficulty> SuffixLevels = new Dictionary<int, Difficulty>
    {
        [0] = Difficulty.Easier,
        [1] = Difficulty.Easier,
        [2] = Difficulty.Easier,
        [4] = Difficulty.Harder,
        [5] = Difficulty.Harder,
    };

    [GeneratedRegex(@"^/?(?<folder>\d{4})/(?<date>\d{6})-(?<slug>[a-z0-9]+(?:-[a-z0-9]+)*)\.html$", RegexOptions.CultureInvariant)]
    private static partial Regex MainPagePattern();

    /// <summary>
    /// 把 RSS 項目的連結辨識為主課程頁。姊妹站宣傳（其他網域）或不符合 <c>/YYMM/YYMMDD-slug.html</c> 的網址回傳 false。
    /// 整個檔名主體都視為 slug（slug 本身可能以數字結尾，例如 <c>paper-boat-6</c>），不在這裡剝除難度後綴。
    /// </summary>
    public static bool TryParseMainPage(string url, out LessonKey key)
    {
        key = null!;
        string path;
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute))
        {
            if (absolute.Scheme is not ("http" or "https")
                || !OriginHosts.Contains(absolute.Host, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
            path = absolute.AbsolutePath;
        }
        else
        {
            path = url;
        }

        var match = MainPagePattern().Match(path);
        if (!match.Success) return false;

        if (!DateOnly.TryParseExact(match.Groups["date"].Value, "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }
        // 月份資料夾必須和日期一致（2612/261210-…）
        if (match.Groups["folder"].Value != match.Groups["date"].Value[..4]) return false;

        key = new LessonKey(date, match.Groups["slug"].Value);
        return true;
    }

    /// <summary>
    /// 某個連結若是這一課的難度頁（<c>{BaseName}-{n}.html</c>，n 為 0/1/2/4/5），回傳其 Level；否則回傳 null。
    /// 連結可以是相對於課程資料夾的檔名、站內絕對路徑或完整網址。
    /// </summary>
    public static int? LevelSuffixOf(LessonKey key, string href)
    {
        var fileName = href.Split('?', '#')[0];
        var slash = fileName.LastIndexOf('/');
        if (slash >= 0) fileName = fileName[(slash + 1)..];

        var prefix = key.BaseName + "-";
        if (!fileName.StartsWith(prefix, StringComparison.Ordinal) || !fileName.EndsWith(".html", StringComparison.Ordinal))
        {
            return null;
        }
        var suffix = fileName[prefix.Length..^".html".Length];
        return suffix.Length == 1 && int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var level)
            && SuffixLevels.ContainsKey(level)
            ? level
            : null;
    }

    /// <summary>
    /// 依主課程頁連到的其他難度頁判斷類別：連到 <c>-0/-1/-2</c> 為 Easier，連到 <c>-4/-5</c> 為 Harder。
    /// 兩種都有或都沒有時無法判斷，回傳 null。
    /// </summary>
    public static Difficulty? Classify(LessonKey key, IEnumerable<string> linkedHrefs)
    {
        var categories = linkedHrefs
            .Select(href => LevelSuffixOf(key, href))
            .OfType<int>()
            .Select(level => SuffixLevels[level])
            .Distinct()
            .ToList();
        return categories.Count == 1 ? categories[0] : null;
    }

    /// <summary>
    /// 某個難度頁的 Level：有後綴就是後綴的數字；無後綴（主課程頁）在 Easier 課是 Level 3、Harder 課是 Level 6。
    /// </summary>
    public static int LevelOf(Difficulty difficulty, int? suffix) => suffix switch
    {
        null => difficulty == Difficulty.Easier ? 3 : 6,
        { } level when SuffixLevels.TryGetValue(level, out var category) && category == difficulty => level,
        _ => throw new ArgumentOutOfRangeException(nameof(suffix), suffix, $"{difficulty} 課沒有 -{suffix} 後綴"),
    };

    /// <summary>這個類別的課有哪些 Level（由低到高）。</summary>
    public static IReadOnlyList<int> LevelsOf(Difficulty difficulty) =>
        difficulty == Difficulty.Easier ? [0, 1, 2, 3] : [4, 5, 6];

    /// <summary>某一 Level 課文頁的相對路徑；Level 3／6 是主課程頁本身（無後綴）。</summary>
    public static string LevelPagePath(LessonKey key, Difficulty difficulty, int level)
    {
        if (!LevelsOf(difficulty).Contains(level))
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, $"{difficulty} 課沒有 Level {level}");
        }
        return level is 3 or 6 ? key.MainPagePath : $"{key.Folder}/{key.BaseName}-{level}.html";
    }

    /// <summary>All 4（Harder 課為 3）Graded Readings 頁的相對路徑：<c>{BaseName}-r.html</c>。</summary>
    public static string GradedReadingsPath(LessonKey key) => $"{key.Folder}/{key.BaseName}-r.html";

    /// <summary>聽力頁的相對路徑：<c>{BaseName}-l.html</c>（Level 3／6 的 5 種語速音檔都在這一頁）。</summary>
    public static string ListeningPagePath(LessonKey key) => $"{key.Folder}/{key.BaseName}-l.html";

    /// <summary>
    /// 某一 Level 聽力頁的相對路徑：Level 3／6 是 <c>{BaseName}-l.html</c>，其他難度是 <c>{BaseName}-{level}l.html</c>
    /// （例如 <c>261210-slug-0l.html</c>）。
    /// </summary>
    public static string ListeningPagePath(LessonKey key, Difficulty difficulty, int level) =>
        IsMainLevel(difficulty, level) ? ListeningPagePath(key) : $"{key.Folder}/{key.BaseName}-{CheckedLevel(difficulty, level)}l.html";

    /// <summary>這個 Level 是不是主課程頁（Easier 課的 Level 3、Harder 課的 Level 6）。</summary>
    public static bool IsMainLevel(Difficulty difficulty, int level) => level == LevelOf(difficulty, null);

    /// <summary>某個音檔在原站的相對路徑，例如 <c>2612/261210-slug-a.mp3</c>（北美中速）。</summary>
    public static string AudioPath(LessonKey key, AudioKind kind) => $"{key.Folder}/{key.BaseName}{AudioKinds.FileSuffix(kind)}.mp3";

    /// <summary>
    /// 某一 Level 的音檔在原站的相對路徑：主課程頁（Level 3／6）同 <see cref="AudioPath(LessonKey, AudioKind)"/>；
    /// 其他難度是 <c>{BaseName}-{level}{ss|s||f|ff}.mp3</c>（例如 <c>2612/261210-slug-0ss.mp3</c>），沒有北美／英國口音之分。
    /// </summary>
    public static string AudioPath(LessonKey key, Difficulty difficulty, int level, AudioKind kind)
    {
        if (IsMainLevel(difficulty, level)) return AudioPath(key, kind);
        var suffix = AudioKinds.LevelFileSuffix(kind)
            ?? throw new ArgumentOutOfRangeException(nameof(kind), kind, "其他難度的聽力頁沒有北美／英國口音之分");
        return $"{key.Folder}/{key.BaseName}-{CheckedLevel(difficulty, level)}{suffix}.mp3";
    }

    private static int CheckedLevel(Difficulty difficulty, int level) =>
        LevelsOf(difficulty).Contains(level)
            ? level
            : throw new ArgumentOutOfRangeException(nameof(level), level, $"{difficulty} 課沒有 Level {level}");

    /// <summary>這一課除了主課程頁以外的 Level（Easier 課 0–2、Harder 課 4–5），各有一頁自己的聽力頁。</summary>
    public static IReadOnlyList<int> OtherLevelsOf(Difficulty difficulty) =>
        [.. LevelsOf(difficulty).Where(level => !IsMainLevel(difficulty, level))];

    /// <summary>
    /// 某個連結若是這一課聽力頁的音檔之一，回傳它的種類；否則（其他難度的音檔、別課的音檔、聽寫單句音檔…）回傳 null。
    /// 連結可以是相對於課程資料夾的檔名、站內絕對路徑或完整網址。
    /// </summary>
    public static AudioKind? AudioKindOf(LessonKey key, string href)
    {
        var fileName = FileNameOf(href);
        foreach (var kind in AudioKinds.All)
        {
            if (kind == AudioKind.Medium) continue;
            if (string.Equals(fileName, $"{key.BaseName}{AudioKinds.FileSuffix(kind)}.mp3", StringComparison.Ordinal)) return kind;
        }
        return null;
    }

    /// <summary>其他難度（非 Level 3／6）的聽力頁裡，某個連結是這個 Level 的哪一種音檔；不是就回傳 null。</summary>
    public static AudioKind? AudioKindOf(LessonKey key, Difficulty difficulty, int level, string href)
    {
        if (IsMainLevel(difficulty, level)) return AudioKindOf(key, href);
        var fileName = FileNameOf(href);
        foreach (var kind in AudioKinds.All)
        {
            if (AudioKinds.LevelFileSuffix(kind) is not { } suffix) continue;
            if (string.Equals(fileName, $"{key.BaseName}-{level}{suffix}.mp3", StringComparison.Ordinal)) return kind;
        }
        return null;
    }

    private static string FileNameOf(string href)
    {
        var fileName = href.Split('?', '#')[0];
        var slash = fileName.LastIndexOf('/');
        return slash >= 0 ? fileName[(slash + 1)..] : fileName;
    }
}
