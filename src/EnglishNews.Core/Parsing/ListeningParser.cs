using AngleSharp.Html.Parser;
using EnglishNews.Core.Lessons;
using EnglishNews.Core.Media;

namespace EnglishNews.Core.Parsing;

/// <summary>聽力頁解析失敗（頁面沒有這一課的任何音檔連結）。</summary>
public sealed class ListeningParseException(string message) : Exception(message);

/// <summary>
/// 解析聽力頁（<c>-l.html</c>）：頁內每個播放器的 <c>&lt;audio&gt;&lt;source src="….mp3"&gt;</c> 就是一個語速／口音的音檔。
/// 以檔名對照課程網址規則（<see cref="LessonUrlScheme.AudioKindOf"/>）辨識種類；
/// 其他難度的音檔、別課的音檔與 ogg 備援檔不是這一課要下載的，一律略過。
/// </summary>
public static class ListeningParser
{
    /// <summary>
    /// 主課程頁（Level 3／6）的聽力頁：回傳這一頁實際提供的音檔種類（由慢到快、不重複）。
    /// 頁面完全沒有這一課的音檔時丟出 <see cref="ListeningParseException"/>。
    /// </summary>
    public static IReadOnlyList<AudioKind> ParseAudioKinds(LessonKey key, string html) =>
        Parse(html, src => LessonUrlScheme.AudioKindOf(key, src), "聽力頁找不到這一課的音檔連結（audio source）");

    /// <summary>
    /// 其他難度的聽力頁（例如 <c>-0l.html</c>）：回傳這一頁實際提供的音檔種類（由慢到快、不重複）。
    /// 頁面完全沒有這個難度的音檔時丟出 <see cref="ListeningParseException"/>。
    /// </summary>
    public static IReadOnlyList<AudioKind> ParseAudioKinds(LessonKey key, Difficulty difficulty, int level, string html) =>
        Parse(html, src => LessonUrlScheme.AudioKindOf(key, difficulty, level, src), $"聽力頁找不到難度 {level} 的音檔連結（audio source）");

    private static IReadOnlyList<AudioKind> Parse(string html, Func<string, AudioKind?> kindOf, string notFound)
    {
        var document = new HtmlParser().ParseDocument(html);
        var sources = document.QuerySelectorAll("audio[src], audio source[src]")
            .Select(e => e.GetAttribute("src")!)
            .Concat(document.QuerySelectorAll("a[href$='.mp3']").Select(e => e.GetAttribute("href")!));

        var kinds = sources
            .Select(kindOf)
            .OfType<AudioKind>()
            .Distinct()
            .Order()
            .ToList();
        return kinds.Count > 0 ? kinds : throw new ListeningParseException(notFound);
    }
}
