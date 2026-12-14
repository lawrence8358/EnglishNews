using EnglishNews.Core;
using EnglishNews.Core.Data;
using EnglishNews.Core.Exercises;
using EnglishNews.Core.Lessons;
using EnglishNews.Core.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace EnglishNews.Web.Api;

/// <summary>一個可播放的音檔：<c>kind</c> 是音檔種類（也是路徑的一段），<c>url</c> 是本站提供的位址（不是原站）。</summary>
public sealed record AudioTrackResponse(string Kind, string Speed, string? Accent, string Url, long SizeBytes,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] TrackTiming? Timing = null);

/// <summary>
/// 閱讀與聽力分頁需要的資訊。<c>status</c> 為 <c>Ready</c>、<c>Pending</c>（還沒下載）或 <c>Failed</c>（原因在 <c>error</c>；
/// 失敗前已下載的音檔仍在 <c>tracks</c>）。<c>level</c> 是這些音檔所屬的難度（沒指定時是主課程頁的 Level 3／6），
/// <c>tracks</c> 只列這個難度的音檔；原站沒有那個難度的音檔時 <c>tracks</c> 為空。
/// <c>imageUrl</c> 是本站提供的課程圖片位址，沒有圖片時為 null。
/// </summary>
public sealed record LessonAudioResponse(string Status, string? Error, int Level, IReadOnlyList<AudioTrackResponse> Tracks, string? ImageUrl);

/// <summary>逐句重播的一句：<c>text</c> 是這一句的文字（聽寫的答案句），<c>audioUrl</c> 是本站提供的單句音檔位址（不是原站）。</summary>
public sealed record ListeningSentenceResponse(int Position, string Text, string AudioUrl);

/// <summary>
/// 一課逐句重播用的句子（#17）。沿用聽寫的 10 段單句音檔，所以只列出「音檔已下載、答案句也解析到」的句子，依句序排列；
/// 這一課沒有聽寫、或音檔都還沒下載時 <c>sentences</c> 為空，前端據此隱藏逐句模式。
/// </summary>
public sealed record LessonSentencesResponse(IReadOnlyList<ListeningSentenceResponse> Sentences);

/// <summary>
/// 聽力音檔與課程圖片：檔案在同步時下載到媒體資料夾，這裡只提供本機檔案，支援 Range 請求
/// （瀏覽器拖曳進度、跳到任意位置都靠它）。任何回應都不含原站網址。
/// </summary>
public static class LessonMediaEndpoints
{
    public static RouteGroupBuilder MapLessonMedia(this RouteGroupBuilder api)
    {
        var lesson = api.MapGroup("/lessons/{id:int}");

        // GET /audio?level=n：這一課某個難度有哪些音檔（語速／口音種類）與下載狀態；沒指定難度就是主課程頁（Level 3／6）
        lesson.MapGet("/audio", async (EnglishNewsDbContext db, AlignmentCatalog catalog, int id, int? level, CancellationToken ct) =>
        {
            var found = await db.Lessons.AsNoTracking().Include(l => l.Audios).SingleOrDefaultAsync(l => l.Id == id, ct);
            if (found is null) return NotFound();
            if (!TryResolveLevel(found.Difficulty, level, out var resolved)) return InvalidLevel(found.Difficulty);

            var tracks = new List<AudioTrackResponse>();
            foreach (var a in found.Audios.Where(a => a.Level == resolved).OrderBy(a => a.Kind))
                tracks.Add(new(AudioKinds.Name(a.Kind), AudioKinds.Speed(a.Kind), AudioKinds.Accent(a.Kind),
                    TrackUrl(id, a.Kind, resolved, found.Difficulty), a.SizeBytes, await catalog.Timing(a, ct)));
            return Results.Ok(new LessonAudioResponse(
                found.MediaStatus.ToString(),
                found.MediaError,
                resolved,
                tracks,
                found.ImageLocalPath is null ? null : $"/api/lessons/{id}/image"));
        });

        // GET /sentences：逐句重播的句子（聽寫的單句音檔與答案句）。原站沒有逐句時間軸，所以逐句重播不切整課音檔，
        // 而是直接播這 10 段單句音檔。句子文字就是聽寫的答案句，公開課程內容的一部分，不含個人資料。
        lesson.MapGet("/sentences", async (EnglishNewsDbContext db, int id, CancellationToken ct) =>
        {
            if (!await db.Lessons.AnyAsync(l => l.Id == id, ct)) return NotFound();
            var dictation = await db.Exercises.AsNoTracking().Include(e => e.Questions)
                .SingleOrDefaultAsync(e => e.LessonId == id && e.Kind == ExerciseKind.Dictation, ct);
            var sentences = dictation is null
                ? []
                : dictation.Questions
                    .Where(q => q.AudioPath is not null && q.Answers.Count > 0)
                    .OrderBy(q => q.Position)
                    .Select(q => new ListeningSentenceResponse(q.Position, q.Answers[0], $"/api/exercises/{dictation.Id}/questions/{q.Position}/audio"))
                    .ToList();
            return Results.Ok(new LessonSentencesResponse(sentences));
        });

        // GET /audio/{kind}：音檔本身，支援 Range（206 Partial Content）
        lesson.MapGet("/audio/{kind}", async (EnglishNewsDbContext db, IOptions<EnglishNewsOptions> options, int id, string kind, int? level, CancellationToken ct) =>
        {
            if (!AudioKinds.TryParse(kind, out var audioKind))
            {
                return Results.NotFound(new ApiError("audio_not_found", "沒有這種語速或口音的音檔"));
            }
            var difficulty = await db.Lessons.AsNoTracking().Where(l => l.Id == id).Select(l => (Difficulty?)l.Difficulty).SingleOrDefaultAsync(ct);
            if (difficulty is null) return NotFound();
            if (!TryResolveLevel(difficulty.Value, level, out var resolved)) return InvalidLevel(difficulty.Value);

            var audio = await db.LessonAudios.AsNoTracking().SingleOrDefaultAsync(a => a.LessonId == id && a.Level == resolved && a.Kind == audioKind, ct);
            if (audio is null) return Results.NotFound(new ApiError("audio_not_found", "這一課沒有這種語速或口音的音檔"));
            return MediaFile(options.Value, audio.LocalPath, "audio/mpeg");
        });

        // GET /image：課程圖片
        lesson.MapGet("/image", async (EnglishNewsDbContext db, IOptions<EnglishNewsOptions> options, int id, CancellationToken ct) =>
        {
            var found = await db.Lessons.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, ct);
            if (found is null) return NotFound();
            if (found.ImageLocalPath is null || LessonMediaLoader.ImageContentTypeOf(found.ImageLocalPath) is not { } type)
            {
                return Results.NotFound(new ApiError("image_not_found", "這一課沒有圖片"));
            }
            return MediaFile(options.Value, found.ImageLocalPath, type);
        });

        return api;
    }

    /// <summary>音檔網址：主課程頁（預設難度）的音檔不帶難度，其他難度加 <c>?level=n</c>。</summary>
    private static string TrackUrl(int id, AudioKind kind, int level, Difficulty difficulty) =>
        LessonUrlScheme.IsMainLevel(difficulty, level)
            ? $"/api/lessons/{id}/audio/{AudioKinds.Name(kind)}"
            : $"/api/lessons/{id}/audio/{AudioKinds.Name(kind)}?level={level}";

    /// <summary>沒指定難度時用主課程頁的 Level；指定的難度必須屬於這一課（Easier 課 0–3、Harder 課 4–6）。</summary>
    private static bool TryResolveLevel(Difficulty difficulty, int? requested, out int level)
    {
        level = requested ?? LessonUrlScheme.LevelOf(difficulty, null);
        return LessonUrlScheme.LevelsOf(difficulty).Contains(level);
    }

    private static IResult InvalidLevel(Difficulty difficulty) =>
        Results.BadRequest(new ApiError("invalid_level", $"這一課的難度只有 {string.Join("、", LessonUrlScheme.LevelsOf(difficulty))}"));

    private static IResult NotFound() => Results.NotFound(new ApiError("lesson_not_found", "找不到這一課"));

    /// <summary>提供媒體資料夾內的檔案（含 Range）。路徑必須在媒體資料夾內，檔案不見時回 404。</summary>
    internal static IResult MediaFile(EnglishNewsOptions options, string localPath, string contentType)
    {
        var media = Path.GetFullPath(options.MediaPath);
        var fullPath = Path.GetFullPath(Path.Combine(media, localPath));
        var info = new FileInfo(fullPath);
        if (!fullPath.StartsWith(media + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !info.Exists)
        {
            return Results.NotFound(new ApiError("media_missing", "檔案不在本機，請管理員重新同步。"));
        }

        var lastModified = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
        var tag = new EntityTagHeaderValue($"\"{info.Length:x}-{lastModified.ToUnixTimeSeconds():x}\"");
        return Results.File(fullPath, contentType, lastModified: lastModified, entityTag: tag, enableRangeProcessing: true);
    }
}
