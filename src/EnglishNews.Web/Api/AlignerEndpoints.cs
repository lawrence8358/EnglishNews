using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EnglishNews.Core;
using EnglishNews.Core.Data;
using EnglishNews.Core.Media;
using EnglishNews.Core.Parsing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnglishNews.Web.Api;

public sealed record TimingUpload(int LessonId, int Level, string Voice, int AudioId, string AudioHash, string TextHash,
    double[] SentenceStarts, double[]? SentenceEnds, string Model, int AlgorithmVersion, int UnmatchedSentences);
public sealed record PendingAlignment(int LessonId, int Level, string Voice, int AudioId, double DurationSeconds,
    string AudioHash, string TextHash, string Title, string[] Sentences);
public sealed record TrackTiming(double[] SentenceStarts, double[]? SentenceEnds, double DurationSeconds);

/// <summary>共用同一套有效性判斷，待辦、管理統計與前端不會對過期時間軸各說各話。</summary>
public sealed class AlignmentCatalog(EnglishNewsDbContext db, IOptions<EnglishNewsOptions> options)
{
    private readonly Dictionary<int, (string Hash, double Duration)?> _inspected = [];
    public static string[] Sentences(LessonLevel level) => level.Paragraphs.SelectMany(ReadingText.SplitSentences).ToArray();

    public async Task<(string Hash, double Duration)?> Inspect(LessonAudio audio, CancellationToken ct)
    {
        if (_inspected.TryGetValue(audio.Id, out var cached)) return cached;
        var root = Path.GetFullPath(options.Value.MediaPath);
        var path = Path.GetFullPath(Path.Combine(root, audio.LocalPath));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(path)) return null;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path, ct);
            var duration = AudioTimingRules.Mp3Duration(bytes);
            return _inspected[audio.Id] = duration > 0 ? (AudioTimingRules.Hash(bytes), duration) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static bool Current(LessonAudioTiming timing, PendingAlignment item) => timing.AudioId == item.AudioId
        && timing.AudioHash == item.AudioHash && timing.TextHash == item.TextHash
        && timing.AlgorithmVersion >= AudioTimingRules.AlgorithmVersion;

    public async Task<List<PendingAlignment>> Items(CancellationToken ct)
    {
        var audios = await db.LessonAudios.AsNoTracking().Where(a => a.Kind == AudioKind.Medium || a.Kind == AudioKind.MediumBritish || a.Kind == AudioKind.MediumAmerican)
            .OrderBy(a => a.LessonId).ThenBy(a => a.Level).ThenBy(a => a.Kind).ToListAsync(ct);
        var levels = await db.LessonLevels.AsNoTracking().ToListAsync(ct);
        var lessons = await db.Lessons.AsNoTracking().ToDictionaryAsync(l => l.Id, ct);
        var items = new List<PendingAlignment>();
        foreach (var audio in audios)
        {
            var level = levels.SingleOrDefault(l => l.LessonId == audio.LessonId && l.Level == audio.Level);
            if (level is null || Sentences(level) is not { Length: > 0 } sentences || await Inspect(audio, ct) is not { } info) continue;
            items.Add(new(audio.LessonId, audio.Level, AudioTimingRules.Voice(audio.Kind), audio.Id, info.Duration, info.Hash,
                AudioTimingRules.TextHash(sentences), lessons[audio.LessonId].Title, sentences));
        }
        return items;
    }

    public async Task<TrackTiming?> Timing(LessonAudio audio, CancellationToken ct)
    {
        var voice = AudioTimingRules.Voice(audio.Kind);
        // 其他語速屬英國中速；低難度沒有標口音，使用 default。
        var reference = await db.LessonAudios.AsNoTracking().SingleOrDefaultAsync(a => a.LessonId == audio.LessonId && a.Level == audio.Level
            && a.Kind == (voice == "american" ? AudioKind.MediumAmerican : AudioKind.MediumBritish), ct)
            ?? (voice == "american" ? null : await db.LessonAudios.AsNoTracking().SingleOrDefaultAsync(a => a.LessonId == audio.LessonId && a.Level == audio.Level && a.Kind == AudioKind.Medium, ct));
        if (reference is null) return null;
        voice = AudioTimingRules.Voice(reference.Kind);
        var timing = await db.LessonAudioTimings.AsNoTracking().SingleOrDefaultAsync(t => t.LessonId == audio.LessonId && t.Level == audio.Level && t.Voice == voice, ct);
        var level = await db.LessonLevels.AsNoTracking().SingleOrDefaultAsync(l => l.LessonId == audio.LessonId && l.Level == audio.Level, ct);
        if (timing is null || level is null || timing.AlgorithmVersion < AudioTimingRules.AlgorithmVersion || timing.AudioId != reference.Id
            || timing.TextHash != AudioTimingRules.TextHash(Sentences(level)) || await Inspect(reference, ct) is not { } source || source.Hash != timing.AudioHash
            || await Inspect(audio, ct) is not { } target) return null;
        var ratio = target.Duration / source.Duration;
        return new(JsonSerializer.Deserialize<double[]>(timing.SentenceStarts)!.Select(s => s * ratio).ToArray(),
            timing.SentenceEnds is null ? null : JsonSerializer.Deserialize<double[]>(timing.SentenceEnds)!.Select(s => s * ratio).ToArray(), target.Duration);
    }
}

public static class AlignerEndpoints
{
    public static void MapAligner(this WebApplication app)
    {
        // 獨立於一般 /api 群組，工具權杖沒有 Content、Member 或 Admin 身分。
        var tool = app.MapGroup("/api/aligner").RequireAuthorization(AlignerAuth.Policy);
        tool.MapGet("/pending", async (int? limit, EnglishNewsDbContext db, AlignmentCatalog catalog, CancellationToken ct) =>
        {
            if (limit is < 1 or > 100) return Results.BadRequest(new ApiError("invalid_limit", "limit 必須介於 1–100。"));
            var timings = await db.LessonAudioTimings.AsNoTracking().ToListAsync(ct);
            return Results.Ok((await catalog.Items(ct)).Where(i => !timings.Any(t => t.LessonId == i.LessonId && t.Level == i.Level && t.Voice == i.Voice && AlignmentCatalog.Current(t, i))).Take(limit ?? 20));
        });
        tool.MapGet("/audio/{audioId:int}", async (int audioId, EnglishNewsDbContext db, IOptions<EnglishNewsOptions> options, CancellationToken ct) =>
        {
            var audio = await db.LessonAudios.AsNoTracking().SingleOrDefaultAsync(a => a.Id == audioId, ct);
            return audio is null ? Results.NotFound() : LessonMediaEndpoints.MediaFile(options.Value, audio.LocalPath, "audio/mpeg");
        });
        tool.MapPut("/timings", async (TimingUpload request, EnglishNewsDbContext db, AlignmentCatalog catalog, CancellationToken ct) =>
        {
            var audio = await db.LessonAudios.AsNoTracking().SingleOrDefaultAsync(a => a.Id == request.AudioId && a.LessonId == request.LessonId && a.Level == request.Level, ct);
            var level = await db.LessonLevels.AsNoTracking().SingleOrDefaultAsync(l => l.LessonId == request.LessonId && l.Level == request.Level, ct);
            if (audio is null || level is null || !AudioTimingRules.IsReference(audio.Kind) || AudioTimingRules.Voice(audio.Kind) != request.Voice)
                return Results.BadRequest(new ApiError("invalid_source", "課程、難度、口音與中速音檔不一致。"));
            if (await catalog.Inspect(audio, ct) is not { } info) return Results.Conflict(new ApiError("audio_missing", "音檔無法讀取。"));
            var sentences = AlignmentCatalog.Sentences(level);
            if (info.Hash != request.AudioHash || AudioTimingRules.TextHash(sentences) != request.TextHash)
                return Results.Conflict(new ApiError("source_changed", "音檔或課文已更新，請重新取得待辦。"));
            if (string.IsNullOrWhiteSpace(request.Model) || request.Model.Length > 100 || request.AlgorithmVersion < AudioTimingRules.AlgorithmVersion)
                return Results.BadRequest(new ApiError("invalid_algorithm", "模型不得空白，演算法版本過舊。"));
            if (AudioTimingRules.Validate(request.SentenceStarts, request.SentenceEnds, sentences.Length, info.Duration, request.UnmatchedSentences) is { } error)
                return Results.BadRequest(new ApiError("invalid_timings", error));
            var timing = await db.LessonAudioTimings.SingleOrDefaultAsync(t => t.LessonId == request.LessonId && t.Level == request.Level && t.Voice == request.Voice, ct);
            if (timing is null)
            {
                timing = new() { LessonId = request.LessonId, Level = request.Level, Voice = request.Voice, AudioHash = "", TextHash = "", SentenceStarts = "", Model = "" };
                db.LessonAudioTimings.Add(timing);
            }
            timing.AudioId = audio.Id;
            timing.AudioHash = info.Hash;
            timing.TextHash = request.TextHash;
            timing.DurationSeconds = info.Duration;
            timing.SentenceStarts = JsonSerializer.Serialize(request.SentenceStarts);
            timing.SentenceEnds = request.SentenceEnds is null ? null : JsonSerializer.Serialize(request.SentenceEnds);
            timing.Model = request.Model;
            timing.AlgorithmVersion = request.AlgorithmVersion;
            timing.UnmatchedSentences = request.UnmatchedSentences;
            timing.CreatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        var admin = app.MapGroup("/api/admin/aligner").RequireAdmin();
        admin.MapGet("/status", async (EnglishNewsDbContext db, AlignmentCatalog catalog, CancellationToken ct) =>
        {
            var items = await catalog.Items(ct);
            var timings = await db.LessonAudioTimings.AsNoTracking().ToListAsync(ct);
            var aligned = items.Count(i => timings.Any(t => t.LessonId == i.LessonId && t.Level == i.Level && t.Voice == i.Voice && AlignmentCatalog.Current(t, i)));
            var tokens = await db.AlignerTokens.AsNoTracking().OrderByDescending(t => t.Id).Select(t => new { t.Id, t.CreatedAt, t.DisabledAt, t.LastSeenAt }).ToListAsync(ct);
            return Results.Ok(new { aligned, pending = items.Count - aligned, lastSeenAt = tokens.Max(t => t.LastSeenAt), tokens, algorithmVersion = AudioTimingRules.AlgorithmVersion });
        });
        admin.MapPost("/tokens", async (HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var saved = new AlignerToken { Hash = AudioTimingRules.Hash(Encoding.UTF8.GetBytes(token)), CreatedAt = DateTime.UtcNow };
            db.AlignerTokens.Add(saved);
            await db.SaveChangesAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { saved.Id, token });
        });
        admin.MapDelete("/tokens/{id:int}", async (int id, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var token = await db.AlignerTokens.SingleOrDefaultAsync(t => t.Id == id, ct);
            if (token is null) return Results.NotFound();
            token.DisabledAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        admin.MapPost("/tokens/{id:int}/regenerate", async (int id, HttpContext http, EnglishNewsDbContext db, CancellationToken ct) =>
        {
            var previous = await db.AlignerTokens.SingleOrDefaultAsync(t => t.Id == id && t.DisabledAt == null, ct);
            if (previous is null) return Results.NotFound();
            previous.DisabledAt = DateTime.UtcNow;
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var saved = new AlignerToken { Hash = AudioTimingRules.Hash(Encoding.UTF8.GetBytes(token)), CreatedAt = DateTime.UtcNow };
            db.AlignerTokens.Add(saved);
            await db.SaveChangesAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { saved.Id, token });
        });
    }
}
