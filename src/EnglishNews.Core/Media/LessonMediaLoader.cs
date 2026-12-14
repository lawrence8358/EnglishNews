using System.Net;
using System.Text.RegularExpressions;
using EnglishNews.Core.Data;
using EnglishNews.Core.Lessons;
using EnglishNews.Core.Parsing;
using EnglishNews.Core.Source;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnglishNews.Core.Media;

/// <summary>
/// 一課的音檔與圖片：由各難度的聽力頁（主課程頁 <c>-l.html</c>、其他難度 <c>-0l.html</c> 等）找出 5 種語速的 MP3
/// （主課程頁的中速另有北美／英國口音），連同課程圖片（主課程頁的 og:image）下載到
/// 媒體資料夾（<c>{MediaPath}/audio/…</c>、<c>{MediaPath}/images/…</c>），資料庫只記相對路徑。
/// 網站任何地方都不外連原站資源：之後 API 只提供這些本機檔案。
/// <para>
/// 已下載的檔案（資料庫有記錄、檔案還在）不會重抓，所以失敗後再同步只會補抓缺的檔案。
/// 單一檔案失敗不影響其他檔案：成功的照常保存，失敗的原因合併成一則回傳。
/// </para>
/// </summary>
public sealed partial class LessonMediaLoader(
    SourceFetcher fetcher,
    IOptions<EnglishNewsOptions> options,
    ILogger<LessonMediaLoader> logger)
{
    private const string AudioFolder = "audio";
    private const string ImageFolder = "images";

    /// <summary>可提供的圖片格式與對應的 Content-Type；原站圖片以外的副檔名一律不下載。</summary>
    private static readonly IReadOnlyDictionary<string, string> ImageTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
    };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_\-]*(?:/[A-Za-z0-9][A-Za-z0-9_\-]*)*\.[A-Za-z0-9]{2,5}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeSourcePath();

    public static string? ImageContentTypeOf(string path) =>
        ImageTypes.TryGetValue(Path.GetExtension(path), out var type) ? type : null;

    /// <summary>
    /// 下載這一課缺少的音檔與圖片（呼叫端負責 SaveChanges）。回傳失敗原因；全部就緒時回傳 null。
    /// 既有課程必須已載入 <see cref="Lesson.Audios"/>（Include）。
    /// </summary>
    public async Task<string?> LoadAsync(Lesson lesson, CancellationToken cancellationToken)
    {
        var key = new LessonKey(lesson.Date, lesson.Slug);
        var problems = new List<string>();

        await LoadAudiosAsync(lesson, key, problems, cancellationToken);
        await LoadImageAsync(lesson, problems, cancellationToken);

        if (problems.Count == 0)
        {
            lesson.MediaStatus = LessonMediaStatus.Ready;
            lesson.MediaError = null;
            return null;
        }

        var reason = $"音檔與圖片下載失敗：{string.Join("；", problems)}";
        lesson.MediaStatus = LessonMediaStatus.Failed;
        lesson.MediaError = reason.Length > 1000 ? reason[..1000] : reason;
        return lesson.MediaError;
    }

    private async Task LoadAudiosAsync(Lesson lesson, LessonKey key, List<string> problems, CancellationToken cancellationToken)
    {
        // 主課程頁（Level 3／6）的聽力頁最重要：閱讀與聽力分頁預設都播這一組，所以先下載，也不能沒有
        var mainLevel = LessonUrlScheme.LevelOf(lesson.Difficulty, null);
        await LoadLevelAudiosAsync(lesson, key, mainLevel, required: true, problems, cancellationToken);

        // 其他難度（Easier 課 Level 0–2、Harder 課 Level 4–5）各有自己的聽力頁；原站沒有那一頁（404）就是沒有那個難度的音檔，不算失敗
        foreach (var level in LessonUrlScheme.OtherLevelsOf(lesson.Difficulty))
        {
            await LoadLevelAudiosAsync(lesson, key, level, required: false, problems, cancellationToken);
        }
    }

    private async Task LoadLevelAudiosAsync(Lesson lesson, LessonKey key, int level, bool required, List<string> problems, CancellationToken cancellationToken)
    {
        var listeningPath = LessonUrlScheme.ListeningPagePath(key, lesson.Difficulty, level);
        IReadOnlyList<AudioKind> kinds;
        try
        {
            var html = await fetcher.GetPageAsync(listeningPath, cancellationToken);
            kinds = LessonUrlScheme.IsMainLevel(lesson.Difficulty, level)
                ? ListeningParser.ParseAudioKinds(key, html)
                : ListeningParser.ParseAudioKinds(key, lesson.Difficulty, level, html);
        }
        catch (SourceFetchException ex) when (!required && ex.Status == HttpStatusCode.NotFound)
        {
            logger.LogInformation("這一課沒有難度 {Level} 的聽力頁 {Path}", level, listeningPath);
            return;
        }
        catch (SourceFetchException ex)
        {
            problems.Add($"聽力頁 {listeningPath} {ex.Reason}");
            return;
        }
        catch (ListeningParseException ex)
        {
            problems.Add($"聽力頁 {listeningPath} {ex.Message}");
            return;
        }

        foreach (var kind in kinds)
        {
            var sourcePath = LessonUrlScheme.AudioPath(key, lesson.Difficulty, level, kind);
            var localPath = $"{AudioFolder}/{key.Folder}/{Path.GetFileName(sourcePath)}";
            var existing = lesson.Audios.SingleOrDefault(a => a.Level == level && a.Kind == kind);
            if (existing is not null && HasFile(existing.LocalPath)) continue;

            try
            {
                var size = await DownloadAsync(sourcePath, localPath, cancellationToken);
                if (existing is null)
                {
                    lesson.Audios.Add(new LessonAudio { Level = level, Kind = kind, LocalPath = localPath, SizeBytes = size });
                }
                else
                {
                    existing.LocalPath = localPath;
                    existing.SizeBytes = size;
                }
            }
            catch (SourceFetchException ex)
            {
                logger.LogWarning("音檔 {Path} 下載失敗：{Reason}", sourcePath, ex.Reason);
                problems.Add($"{sourcePath} {ex.Reason}");
            }
        }
    }

    /// <summary>
    /// 這一課已標成「就緒」的音檔與圖片是不是真的都在：主課程頁（Level 3／6）至少要有一個音檔、每個已記錄的音檔檔案都還在、
    /// 有圖片的話圖片檔也在。不是的話，同步不能略過這一課，要補抓（例如資料庫記著就緒、媒體資料夾卻是空的，
    /// 或只下載到一半就被中斷）。既有課程必須已載入 <see cref="Lesson.Audios"/>。
    /// </summary>
    public bool IsMediaIntact(Lesson lesson)
    {
        var mainLevel = LessonUrlScheme.LevelOf(lesson.Difficulty, null);
        if (!lesson.Audios.Any(a => a.Level == mainLevel)) return false;
        if (lesson.Audios.Any(a => !HasFile(a.LocalPath))) return false;
        return string.IsNullOrEmpty(lesson.ImageSourcePath) || (lesson.ImageLocalPath is not null && HasFile(lesson.ImageLocalPath));
    }

    private async Task LoadImageAsync(Lesson lesson, List<string> problems, CancellationToken cancellationToken)
    {
        // 主課程頁沒有圖片時不算失敗
        if (string.IsNullOrEmpty(lesson.ImageSourcePath)) return;
        if (lesson.ImageLocalPath is not null && HasFile(lesson.ImageLocalPath)) return;

        var sourcePath = lesson.ImageSourcePath.TrimStart('/');
        if (!SafeSourcePath().IsMatch(sourcePath) || ImageContentTypeOf(sourcePath) is null)
        {
            problems.Add($"{sourcePath} 不是可下載的圖片路徑");
            return;
        }

        var localPath = $"{ImageFolder}/{sourcePath}";
        try
        {
            await DownloadAsync(sourcePath, localPath, cancellationToken);
            lesson.ImageLocalPath = localPath;
        }
        catch (SourceFetchException ex)
        {
            logger.LogWarning("圖片 {Path} 下載失敗：{Reason}", sourcePath, ex.Reason);
            problems.Add($"{sourcePath} {ex.Reason}");
        }
    }

    /// <summary>媒體資料夾裡已經有這個檔案（而且不是空的）。</summary>
    public bool HasFile(string localPath) =>
        new FileInfo(Path.Combine(options.Value.MediaPath, localPath)) is { Exists: true, Length: > 0 };

    /// <summary>某個原站 MP3（例如 <c>2612/261210-slug-01.mp3</c>）下載後在媒體資料夾內的相對路徑。</summary>
    public static string LocalAudioPath(string sourcePath) => $"{AudioFolder}/{sourcePath}";

    /// <summary>確保原站的檔案已下載到媒體資料夾：已經有就不重抓（失敗後再同步只補缺的）。失敗時丟出 <see cref="SourceFetchException"/>。</summary>
    public async Task EnsureFileAsync(string sourcePath, string localPath, CancellationToken cancellationToken)
    {
        if (HasFile(localPath)) return;
        await DownloadAsync(sourcePath, localPath, cancellationToken);
    }

    /// <summary>下載到媒體資料夾：先寫暫存檔再改名，中途失敗不會留下半個檔案。回傳檔案大小。</summary>
    private async Task<long> DownloadAsync(string sourcePath, string localPath, CancellationToken cancellationToken)
    {
        var bytes = await fetcher.GetFileAsync(sourcePath, cancellationToken);
        if (bytes.Length == 0) throw new SourceFetchException(sourcePath, "下載的檔案是空的");

        var media = Path.GetFullPath(options.Value.MediaPath);
        var fullPath = Path.GetFullPath(Path.Combine(media, localPath));
        if (!fullPath.StartsWith(media + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new SourceFetchException(sourcePath, "網址路徑不合法");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temp = fullPath + ".part";
        await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
        File.Move(temp, fullPath, overwrite: true);
        return bytes.Length;
    }
}
