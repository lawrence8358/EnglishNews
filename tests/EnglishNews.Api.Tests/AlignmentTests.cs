using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Core.Data;
using EnglishNews.Core.Media;
using EnglishNews.Web.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnglishNews.Api.Tests;

public sealed class AlignmentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void 時間軸驗證拒絕句數_遞增_長度_句尾與未對上句數錯誤()
    {
        Assert.Null(AudioTimingRules.Validate([1, 3], [2, 4], 2, 5, 0));
        Assert.NotNull(AudioTimingRules.Validate([1], null, 2, 5, 0));
        Assert.NotNull(AudioTimingRules.Validate([2, 2], null, 2, 5, 0));
        Assert.NotNull(AudioTimingRules.Validate([2, 1], null, 2, 5, 0));
        Assert.NotNull(AudioTimingRules.Validate([1, 5], null, 2, 5, 0));
        Assert.NotNull(AudioTimingRules.Validate([double.NaN, 3], null, 2, 5, 0));
        Assert.NotNull(AudioTimingRules.Validate([1, 3], [4, 4], 2, 5, 0));
        Assert.NotNull(AudioTimingRules.Validate([1, 3], null, 2, 5, 3));
    }

    // 自製 MPEG1 Layer III 音框，不含原站資料；每框 1152/44100 秒。
    private static byte[] Frames(int count)
    {
        var bytes = new byte[417 * count];
        for (var i = 0; i < count; i++) { bytes[i * 417] = 255; bytes[i * 417 + 1] = 251; bytes[i * 417 + 2] = 144; }
        return bytes;
    }

    [Fact]
    public void 音框長度支援不同檔案長度且忽略無效檔案()
    {
        Assert.Equal(100 * 1152d / 44100, AudioTimingRules.Mp3Duration(Frames(100)), 8);
        Assert.Equal(0, AudioTimingRules.Mp3Duration("not an mp3"u8));
    }

    private static async Task<int> Seed(TestApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
        Directory.CreateDirectory(factory.MediaPath);
        await File.WriteAllBytesAsync(Path.Combine(factory.MediaPath, "medium.mp3"), Frames(200), Ct);
        await File.WriteAllBytesAsync(Path.Combine(factory.MediaPath, "slow.mp3"), Frames(400), Ct);
        var lesson = new Lesson { Slug = "test-timing", Title = "A fictional clock", SourcePath = "test.html", ContentStatus = LessonContentStatus.Ready,
            Levels = [new() { Level = 3, Paragraphs = ["Mira builds a clock. The clock rings."], WordCount = 9 }],
            Audios = [new() { Level = 3, Kind = AudioKind.MediumBritish, LocalPath = "medium.mp3" }, new() { Level = 3, Kind = AudioKind.Slowest, LocalPath = "slow.mp3" }] };
        db.Lessons.Add(lesson);
        await db.SaveChangesAsync(Ct);
        return lesson.Id;
    }

    private sealed record Secret(int Id, string Token);
    private sealed record AudioResponse(AudioTrackResponse[] Tracks);

    [Fact]
    public async Task 權杖隔離_待辦上傳_語速換算_來源變更與停用都生效()
    {
        await using var factory = new TestApiFactory();
        using var admin = await factory.CreateAdminClientAsync();
        var id = await Seed(factory);
        using var tool = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await tool.GetAsync("/api/aligner/pending", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/aligner/pending", Ct)).StatusCode);
        var secret = (await (await admin.PostAsync("/api/admin/aligner/tokens", null, Ct)).Content.ReadFromJsonAsync<Secret>(Ct))!;
        tool.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secret.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tool.GetAsync("/api/lessons", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tool.GetAsync("/api/admin/aligner/status", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tool.GetAsync("/api/me", Ct)).StatusCode);
        var item = Assert.Single((await tool.GetFromJsonAsync<PendingAlignment[]>("/api/aligner/pending?limit=1", Ct))!);
        Assert.Equal("british", item.Voice);
        Assert.Equal(2, item.Sentences.Length);
        Assert.Equal(HttpStatusCode.OK, (await tool.GetAsync($"/api/aligner/audio/{item.AudioId}", Ct)).StatusCode);
        var upload = new TimingUpload(id, 3, item.Voice, item.AudioId, item.AudioHash, item.TextHash, [1, 3], [2, 4], "test-model", 1, 0);
        Assert.Equal(HttpStatusCode.Conflict, (await tool.PutAsJsonAsync("/api/aligner/timings", upload with { AudioHash = "wrong" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tool.PutAsJsonAsync("/api/aligner/timings", upload with { TextHash = "wrong" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tool.PutAsJsonAsync("/api/aligner/timings", upload with { SentenceStarts = [1] }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tool.PutAsJsonAsync("/api/aligner/timings", upload with { SentenceStarts = [3, 2] }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tool.PutAsJsonAsync("/api/aligner/timings", upload with { SentenceStarts = [1, 100] }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await tool.PutAsJsonAsync("/api/aligner/timings", upload, Ct)).StatusCode);
        Assert.Empty((await tool.GetFromJsonAsync<PendingAlignment[]>("/api/aligner/pending", Ct))!);
        var tracks = (await admin.GetFromJsonAsync<AudioResponse>($"/api/lessons/{id}/audio", Ct))!.Tracks;
        Assert.Equal(1, tracks.Single(t => t.Kind == "medium-british").Timing!.SentenceStarts[0]);
        Assert.Equal(2, tracks.Single(t => t.Kind == "slowest").Timing!.SentenceStarts[0], 6);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
            Assert.NotEqual(secret.Token, (await db.AlignerTokens.SingleAsync(Ct)).Hash);
            Assert.NotNull((await db.AlignerTokens.SingleAsync(Ct)).LastSeenAt);
            (await db.LessonLevels.SingleAsync(Ct)).Paragraphs = ["Changed sentence. Another sentence."];
            await db.SaveChangesAsync(Ct);
        }
        Assert.Single((await tool.GetFromJsonAsync<PendingAlignment[]>("/api/aligner/pending", Ct))!);
        Assert.All((await admin.GetFromJsonAsync<AudioResponse>($"/api/lessons/{id}/audio", Ct))!.Tracks, t => Assert.Null(t.Timing));
        await admin.DeleteAsync($"/api/admin/aligner/tokens/{secret.Id}", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tool.GetAsync("/api/aligner/pending", Ct)).StatusCode);
    }

    [Fact]
    public async Task 重新產生撤銷舊權杖_舊演算法與變動音檔回到待辦_北美獨立()
    {
        await using var factory = new TestApiFactory();
        using var admin = await factory.CreateAdminClientAsync();
        var id = await Seed(factory);
        using var member = await factory.CreateMemberClientAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync("/api/admin/aligner/tokens", null, Ct)).StatusCode);
        var secret = (await (await admin.PostAsync("/api/admin/aligner/tokens", null, Ct)).Content.ReadFromJsonAsync<Secret>(Ct))!;
        using var tool = factory.CreateClient();
        tool.DefaultRequestHeaders.Authorization = new("Bearer", secret.Token);
        var replacement = (await (await admin.PostAsync($"/api/admin/aligner/tokens/{secret.Id}/regenerate", null, Ct)).Content.ReadFromJsonAsync<Secret>(Ct))!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await tool.GetAsync("/api/aligner/pending", Ct)).StatusCode);
        tool.DefaultRequestHeaders.Authorization = new("Bearer", replacement.Token);
        var item = Assert.Single((await tool.GetFromJsonAsync<PendingAlignment[]>("/api/aligner/pending", Ct))!);
        var upload = new TimingUpload(id, 3, item.Voice, item.AudioId, item.AudioHash, item.TextHash, [1, 3], null, "test-model", 1, 0);
        Assert.Equal(HttpStatusCode.NoContent, (await tool.PutAsJsonAsync("/api/aligner/timings", upload, Ct)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
            (await db.LessonAudioTimings.SingleAsync(Ct)).AlgorithmVersion = 0;
            db.LessonAudios.Add(new() { LessonId = id, Level = 3, Kind = AudioKind.MediumAmerican, LocalPath = "medium.mp3" });
            await db.SaveChangesAsync(Ct);
        }
        Assert.Equal(2, (await tool.GetFromJsonAsync<PendingAlignment[]>("/api/aligner/pending", Ct))!.Length);
        Assert.All((await admin.GetFromJsonAsync<AudioResponse>($"/api/lessons/{id}/audio", Ct))!.Tracks, t => Assert.Null(t.Timing));
        Assert.Equal(HttpStatusCode.NoContent, (await tool.PutAsJsonAsync("/api/aligner/timings", upload, Ct)).StatusCode);
        var american = Assert.Single((await tool.GetFromJsonAsync<PendingAlignment[]>("/api/aligner/pending", Ct))!);
        Assert.Equal("american", american.Voice);
        var tracks = (await admin.GetFromJsonAsync<AudioResponse>($"/api/lessons/{id}/audio", Ct))!.Tracks;
        Assert.NotNull(tracks.Single(t => t.Kind == "medium-british").Timing);
        Assert.Null(tracks.Single(t => t.Kind == "medium-american").Timing);
        var bytes = Frames(200);
        bytes[50] = 1;
        await File.WriteAllBytesAsync(Path.Combine(factory.MediaPath, "medium.mp3"), bytes, Ct);
        Assert.Equal(2, (await tool.GetFromJsonAsync<PendingAlignment[]>("/api/aligner/pending", Ct))!.Length);
        Assert.All((await admin.GetFromJsonAsync<AudioResponse>($"/api/lessons/{id}/audio", Ct))!.Tracks, t => Assert.Null(t.Timing));
        Assert.Equal(HttpStatusCode.BadRequest, (await tool.GetAsync("/api/aligner/pending?limit=101", Ct)).StatusCode);
    }
}
