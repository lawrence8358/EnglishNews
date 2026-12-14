namespace EnglishNews.Core.Media;

/// <summary>
/// 一課聽力頁的音檔種類：5 種語速。主課程頁（Level 3／6）的聽力頁（<c>-l.html</c>）有 6 個音檔，中速有北美與英國兩種口音；
/// 其他難度（Level 0–2、4–5）的聽力頁（<c>-0l.html</c> 等）只有 5 個，中速只有一種（<see cref="Medium"/>，原站沒有標明口音）。
/// 列舉順序就是畫面上的排列順序（由慢到快）。
/// </summary>
public enum AudioKind
{
    /// <summary>最慢（<c>-ss.mp3</c>）。</summary>
    Slowest,

    /// <summary>慢（<c>-s.mp3</c>）。</summary>
    Slower,

    /// <summary>中速，北美口音（<c>-a.mp3</c>）。</summary>
    MediumAmerican,

    /// <summary>中速，英國口音（<c>slug.mp3</c>，無後綴）。</summary>
    MediumBritish,

    /// <summary>中速，原站沒有標明口音（其他難度的聽力頁只有這一種中速，例如 <c>slug-0.mp3</c>）。</summary>
    Medium,

    /// <summary>快（<c>-f.mp3</c>）。</summary>
    Faster,

    /// <summary>最快（<c>-ff.mp3</c>）。</summary>
    Fastest,
}

/// <summary>音檔種類的規則：原站檔名後綴、對外的名稱（API 路徑與回傳值）、語速與口音。</summary>
public static class AudioKinds
{
    public static IReadOnlyList<AudioKind> All { get; } = Enum.GetValues<AudioKind>();

    /// <summary>原站 MP3 檔名在 <c>{日期}-{slug}</c> 之後、<c>.mp3</c> 之前的部分。</summary>
    public static string FileSuffix(AudioKind kind) => kind switch
    {
        AudioKind.Slowest => "-ss",
        AudioKind.Slower => "-s",
        AudioKind.MediumAmerican => "-a",
        AudioKind.MediumBritish => "",
        AudioKind.Medium => throw new ArgumentOutOfRangeException(nameof(kind), kind, "沒有口音標示的中速只出現在其他難度，檔名見 LevelFileSuffix"),
        AudioKind.Faster => "-f",
        AudioKind.Fastest => "-ff",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// 其他難度（非 Level 3／6）的 MP3 檔名在 <c>{日期}-{slug}-{level}</c> 之後、<c>.mp3</c> 之前的部分
    /// （例如 <c>-0ss.mp3</c>、<c>-0.mp3</c>）；北美／英國口音只有主課程頁才有，其他難度回傳 null。
    /// </summary>
    public static string? LevelFileSuffix(AudioKind kind) => kind switch
    {
        AudioKind.Slowest => "ss",
        AudioKind.Slower => "s",
        AudioKind.Medium => "",
        AudioKind.Faster => "f",
        AudioKind.Fastest => "ff",
        _ => null,
    };

    /// <summary>對外的名稱（kebab-case），用在 API 路徑與回傳值，例如 <c>medium-american</c>。</summary>
    public static string Name(AudioKind kind) => kind switch
    {
        AudioKind.Slowest => "slowest",
        AudioKind.Slower => "slower",
        AudioKind.MediumAmerican => "medium-american",
        AudioKind.MediumBritish => "medium-british",
        AudioKind.Medium => "medium",
        AudioKind.Faster => "faster",
        AudioKind.Fastest => "fastest",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>語速：<c>slowest</c>、<c>slower</c>、<c>medium</c>、<c>faster</c>、<c>fastest</c>。</summary>
    public static string Speed(AudioKind kind) => kind switch
    {
        AudioKind.MediumAmerican or AudioKind.MediumBritish or AudioKind.Medium => "medium",
        _ => Name(kind),
    };

    /// <summary>口音：只有中速的兩個音檔在原站標明口音（<c>american</c>／<c>british</c>），其餘為 null。</summary>
    public static string? Accent(AudioKind kind) => kind switch
    {
        AudioKind.MediumAmerican => "american",
        AudioKind.MediumBritish => "british",
        _ => null,
    };

    public static bool TryParse(string? name, out AudioKind kind)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), name, StringComparison.Ordinal))
            {
                kind = candidate;
                return true;
            }
        }
        kind = default;
        return false;
    }
}
