using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Core.Data;
using EnglishNews.Web.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 音檔與圖片存本機、聽力音檔 API（#7）：觸發同步 → 呼叫 API → 檢查回傳與 DataRoot 底下的檔案。
/// 假原站讀 <c>tests/fixtures/source-site</c>（真實頁面樣本；MP3 與圖片以自製的靜音 MP3 與小圖代用，不下載原站的音檔）。
/// </summary>
public sealed class LessonMediaTests : IDisposable
{
    private const string Garden = "2612/261210-cloudberry-garden";
    private const string Fox = "2612/261207-clockwork-fox";

    private static readonly string FixturesRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site");
    private static readonly string SupplementRoot = Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin");
    private static readonly byte[] SilentMp3 = File.ReadAllBytes(Path.Combine(FixturesRoot, "audio", "silence.mp3"));
    private static readonly byte[] PlaceholderImage = File.ReadAllBytes(Path.Combine(FixturesRoot, "images", "placeholder.jpg"));

    /// <summary>一課聽力頁的 6 個音檔：種類名稱與原站檔名後綴（由慢到快）。</summary>
    private static readonly (string Kind, string Speed, string? Accent, string Suffix)[] Tracks =
    [
        ("slowest", "slowest", null, "-ss"),
        ("slower", "slower", null, "-s"),
        ("medium-american", "medium", "american", "-a"),
        ("medium-british", "medium", "british", ""),
        ("faster", "faster", null, "-f"),
        ("fastest", "fastest", null, "-ff"),
    ];

    private readonly TestApiFactory _factory = new()
    {
        Origin = new FakeOriginHandler([FixturesRoot, SupplementRoot]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };

    public void Dispose() => _factory.Dispose();

    private async Task<(HttpClient Client, int GardenId, int FoxId)> SyncedAsync()
    {
        var client = await _factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(client)).Status);
        var lessons = await LessonsAsync(client);
        return (client, lessons.Single(l => l.Slug == "cloudberry-garden").Id, lessons.Single(l => l.Slug == "clockwork-fox").Id);
    }

    private static async Task<LessonAudioResponse> AudioAsync(HttpClient client, int id) =>
        (await client.GetFromJsonAsync<LessonAudioResponse>($"/api/lessons/{id}/audio", Ct))!;

    private static async Task<LessonAudioResponse> AudioAsync(HttpClient client, int id, int level) =>
        (await client.GetFromJsonAsync<LessonAudioResponse>($"/api/lessons/{id}/audio?level={level}", Ct))!;

    /// <summary>其他難度的聽力頁有 5 個音檔：5 種語速，中速只有一種（沒有北美／英國口音之分）。</summary>
    private static readonly (string Kind, string Speed, string Suffix)[] LevelTracks =
    [
        ("slowest", "slowest", "ss"),
        ("slower", "slower", "s"),
        ("medium", "medium", ""),
        ("faster", "faster", "f"),
        ("fastest", "fastest", "ff"),
    ];

    [Fact]
    public async Task 同步後每課的音檔清單包含各語速與口音種類()
    {
        var (client, gardenId, foxId) = await SyncedAsync();

        foreach (var id in new[] { gardenId, foxId })
        {
            var audio = await AudioAsync(client, id);
            Assert.Equal("Ready", audio.Status);
            Assert.Null(audio.Error);
            Assert.Equal(Tracks.Select(t => t.Kind), audio.Tracks.Select(t => t.Kind));
            Assert.Equal(Tracks.Select(t => t.Speed), audio.Tracks.Select(t => t.Speed));
            Assert.Equal(Tracks.Select(t => t.Accent), audio.Tracks.Select(t => t.Accent));
            Assert.All(audio.Tracks, t =>
            {
                Assert.Equal($"/api/lessons/{id}/audio/{t.Kind}", t.Url);
                Assert.Equal(SilentMp3.Length, t.SizeBytes);
            });
        }
    }

    [Fact]
    public async Task 手寫補充樣本的課也有完整音檔清單()
    {
        var (client, _, _) = await SyncedAsync();

        // 10 課都要有 6 種音檔（paper-boat-6 的 slug 以數字結尾，也不能弄錯檔名）
        foreach (var lesson in await LessonsAsync(client))
        {
            var audio = await AudioAsync(client, lesson.Id);
            Assert.Equal("Ready", audio.Status);
            Assert.Equal(6, audio.Tracks.Count);
            Assert.Equal(lesson.Difficulty == "Easier" ? 3 : 6, audio.Level);

            // 其他難度（Easier 課 0–2、Harder 課 4–5）各有自己的 5 個音檔
            foreach (var level in lesson.Difficulty == "Easier" ? new[] { 0, 1, 2 } : new[] { 4, 5 })
            {
                var other = await AudioAsync(client, lesson.Id, level);
                Assert.Equal(level, other.Level);
                Assert.Equal(LevelTracks.Select(t => t.Kind), other.Tracks.Select(t => t.Kind));
            }
        }
    }

    [Fact]
    public async Task 各難度的音檔都下載到本機_API_依難度列出並提供檔案()
    {
        var (client, gardenId, foxId) = await SyncedAsync();

        // Easier 課：Level 0–2 各 5 個音檔，檔名 slug-{level}{ss|s||f|ff}.mp3
        foreach (var level in new[] { 0, 1, 2 })
        {
            var audio = await AudioAsync(client, gardenId, level);
            Assert.Equal("Ready", audio.Status);
            Assert.Equal(level, audio.Level);
            Assert.Equal(LevelTracks.Select(t => t.Kind), audio.Tracks.Select(t => t.Kind));
            Assert.Equal(LevelTracks.Select(t => t.Speed), audio.Tracks.Select(t => t.Speed));
            Assert.All(audio.Tracks, t =>
            {
                Assert.Null(t.Accent);
                Assert.Equal($"/api/lessons/{gardenId}/audio/{t.Kind}?level={level}", t.Url);
            });
            foreach (var (_, _, suffix) in LevelTracks)
            {
                var file = Path.Combine(_factory.DataRoot, "media", "audio", "2612", $"261210-cloudberry-garden-{level}{suffix}.mp3");
                Assert.True(File.Exists(file), $"應下載到 {file}");
            }
            var response = await client.GetAsync(audio.Tracks[0].Url, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(SilentMp3, await response.Content.ReadAsByteArrayAsync(Ct));
        }

        // Harder 課：Level 4、5
        foreach (var level in new[] { 4, 5 })
        {
            var audio = await AudioAsync(client, foxId, level);
            Assert.Equal(5, audio.Tracks.Count);
            Assert.True(File.Exists(Path.Combine(_factory.DataRoot, "media", "audio", "2612", $"261207-clockwork-fox-{level}.mp3")));
        }

        // 主課程頁的音檔網址不變（沒有 ?level）
        Assert.All((await AudioAsync(client, gardenId)).Tracks, t => Assert.DoesNotContain("level=", t.Url));
        // 其他難度的音檔不會混進主課程頁的清單
        Assert.Equal(6, (await AudioAsync(client, gardenId)).Tracks.Count);
    }

    [Fact]
    public async Task 難度不屬於這一課時回_400()
    {
        var (client, gardenId, foxId) = await SyncedAsync();

        foreach (var url in new[] { $"/api/lessons/{gardenId}/audio?level=5", $"/api/lessons/{foxId}/audio?level=0", $"/api/lessons/{gardenId}/audio/slowest?level=9" })
        {
            var response = await client.GetAsync(url, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_level", (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
        }
        // 指定的難度那一課有、但沒有這種音檔（其他難度沒有北美／英國口音之分）
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/lessons/{gardenId}/audio/medium-american?level=0", Ct)).StatusCode);
    }

    [Fact]
    public async Task 原站沒有某個難度的聽力頁時不算失敗_該難度沒有音檔()
    {
        _factory.Origin.FailNext($"{Garden}-1l.html", times: 1, HttpStatusCode.NotFound);
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        Assert.Equal("Succeeded", run.Status);
        var gardenId = (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden").Id;
        var none = await AudioAsync(client, gardenId, 1);
        Assert.Equal("Ready", none.Status);
        Assert.Empty(none.Tracks);
        Assert.Equal(5, (await AudioAsync(client, gardenId, 0)).Tracks.Count);
        Assert.Equal(6, (await AudioAsync(client, gardenId)).Tracks.Count);
    }

    [Fact]
    public async Task 主文音檔排在練習之前下載_同步中途被中斷也不會漏掉主文音檔()
    {
        var client = await _factory.CreateAdminClientAsync();

        await RunAsync(client);

        var requests = _factory.Origin.Requests.Select(r => Uri.UnescapeDataString(r.AbsolutePath).TrimStart('/')).ToList();
        var mainMp3 = requests.IndexOf($"{Garden}.mp3");
        var firstExercise = requests.IndexOf($"{Garden}-q.html");
        Assert.True(mainMp3 >= 0 && firstExercise >= 0);
        Assert.True(mainMp3 < firstExercise, "本文音檔（slug.mp3）應該在練習頁之前下載");
    }

    [Fact]
    public async Task 音檔與圖片存在資料根目錄底下_檔名對應原站檔名()
    {
        await SyncedAsync();

        foreach (var (_, _, _, suffix) in Tracks)
        {
            var file = Path.Combine(_factory.DataRoot, "media", "audio", "2612", $"261210-cloudberry-garden{suffix}.mp3");
            Assert.True(File.Exists(file), $"應下載到 {file}");
            Assert.Equal(SilentMp3, await File.ReadAllBytesAsync(file, Ct));
        }
        var image = Path.Combine(_factory.DataRoot, "media", "images", "2612", "261210-cloudberry-garden1.jpg");
        Assert.Equal(PlaceholderImage, await File.ReadAllBytesAsync(image, Ct));
        // 沒有下載到一半的暫存檔
        Assert.Empty(Directory.GetFiles(Path.Combine(_factory.DataRoot, "media"), "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task 音檔端點回傳完整檔案並宣告支援_Range()
    {
        var (client, gardenId, _) = await SyncedAsync();

        var response = await client.GetAsync($"/api/lessons/{gardenId}/audio/medium-american", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("audio/mpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("bytes", response.Headers.AcceptRanges);
        Assert.Equal(SilentMp3, await response.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task 音檔端點支援_Range_請求_回_206_與對應的位元組()
    {
        var (client, gardenId, _) = await SyncedAsync();
        var url = $"/api/lessons/{gardenId}/audio/slowest";

        // 指定起訖：拖曳進度、跳到中間
        var middle = await GetRangeAsync(client, url, new RangeHeaderValue(100, 199));
        Assert.Equal(HttpStatusCode.PartialContent, middle.StatusCode);
        Assert.Equal(new ContentRangeHeaderValue(100, 199, SilentMp3.Length), middle.Content.Headers.ContentRange);
        Assert.Equal(SilentMp3[100..200], await middle.Content.ReadAsByteArrayAsync(Ct));

        // 只給起點：瀏覽器第一次載入常這樣要
        var open = await GetRangeAsync(client, url, new RangeHeaderValue(0, null));
        Assert.Equal(HttpStatusCode.PartialContent, open.StatusCode);
        Assert.Equal(new ContentRangeHeaderValue(0, SilentMp3.Length - 1, SilentMp3.Length), open.Content.Headers.ContentRange);

        // 取最後 50 個位元組
        var tail = await GetRangeAsync(client, url, new RangeHeaderValue(null, 50));
        Assert.Equal(HttpStatusCode.PartialContent, tail.StatusCode);
        Assert.Equal(SilentMp3[^50..], await tail.Content.ReadAsByteArrayAsync(Ct));

        // 超出檔案範圍：416，並告知檔案大小
        var beyond = await GetRangeAsync(client, url, new RangeHeaderValue(SilentMp3.Length + 10, null));
        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, beyond.StatusCode);
        Assert.Equal(new ContentRangeHeaderValue(SilentMp3.Length), beyond.Content.Headers.ContentRange);
    }

    private static async Task<HttpResponseMessage> GetRangeAsync(HttpClient client, string url, RangeHeaderValue range)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = range;
        return await client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task 沒有這種音檔或沒有這一課時回_404()
    {
        var (client, gardenId, _) = await SyncedAsync();

        var unknownKind = await client.GetAsync($"/api/lessons/{gardenId}/audio/loudest", Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknownKind.StatusCode);
        Assert.Equal("audio_not_found", (await unknownKind.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);

        var noLesson = await client.GetAsync("/api/lessons/999999/audio/slowest", Ct);
        Assert.Equal(HttpStatusCode.NotFound, noLesson.StatusCode);
        Assert.Equal("lesson_not_found", (await noLesson.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/lessons/999999/audio", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/lessons/999999/image", Ct)).StatusCode);
    }

    [Fact]
    public async Task 課程圖片由本站提供_不是原站網址()
    {
        var (client, gardenId, _) = await SyncedAsync();

        var audio = await AudioAsync(client, gardenId);
        Assert.Equal($"/api/lessons/{gardenId}/image", audio.ImageUrl);

        var image = await client.GetAsync(audio.ImageUrl, Ct);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal(PlaceholderImage, await image.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task API_回傳的內容完全沒有原站網域()
    {
        var (client, gardenId, foxId) = await SyncedAsync();

        foreach (var url in new[] { $"/api/lessons/{gardenId}/audio", $"/api/lessons/{foxId}/audio", $"/api/lessons/{gardenId}", "/api/lessons" })
        {
            var body = await client.GetStringAsync(url, Ct);
            Assert.DoesNotContain("breakingnewsenglish", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".mp3", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task 已下載的檔案再次同步不重複下載()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);
        var mediaFiles = Tracks.Select(t => $"{Garden}{t.Suffix}.mp3").Concat(Tracks.Select(t => $"{Fox}{t.Suffix}.mp3"))
            .Append($"{Garden}1.jpg").Append($"{Fox}1.jpg").ToList();
        Assert.All(mediaFiles, path => Assert.Equal(1, _factory.Origin.CountRequests(path)));
        var requestsAfterFirst = _factory.Origin.Requests.Count;

        var second = await RunAsync(client);

        Assert.Equal("Succeeded", second.Status);
        Assert.Equal(0, second.NewLessonCount);
        Assert.All(mediaFiles, path => Assert.Equal(1, _factory.Origin.CountRequests(path)));
        // 第二次同步只重讀 RSS，什麼都沒再抓
        Assert.Equal(requestsAfterFirst + 1, _factory.Origin.Requests.Count);
    }

    [Fact]
    public async Task 部分音檔下載失敗時其他檔案保留_下次同步只補抓缺的()
    {
        _factory.Origin.FailNext($"{Garden}-f.mp3", times: 1, HttpStatusCode.NotFound);
        var client = await _factory.CreateAdminClientAsync();

        var first = await RunAsync(client);

        Assert.Equal("CompletedWithErrors", first.Status);
        var failure = Assert.Single(first.Failures);
        Assert.Equal($"{Garden}.html", failure.Item);
        Assert.Contains("音檔與圖片下載失敗", failure.Reason);
        Assert.Contains($"{Garden}-f.mp3", failure.Reason);
        Assert.Contains("404", failure.Reason);

        var gardenId = (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden").Id;
        var partial = await AudioAsync(client, gardenId);
        Assert.Equal("Failed", partial.Status);
        Assert.Equal(failure.Reason, partial.Error);
        Assert.Equal(["slowest", "slower", "medium-american", "medium-british", "fastest"], partial.Tracks.Select(t => t.Kind));
        // 其他課不受影響
        Assert.Equal("Ready", (await AudioAsync(client, (await LessonsAsync(client)).Single(l => l.Slug == "clockwork-fox").Id)).Status);

        var second = await RunAsync(client);

        Assert.Equal("Succeeded", second.Status);
        var recovered = await AudioAsync(client, gardenId);
        Assert.Equal("Ready", recovered.Status);
        Assert.Null(recovered.Error);
        Assert.Equal(6, recovered.Tracks.Count);
        Assert.Equal(2, _factory.Origin.CountRequests($"{Garden}-f.mp3")); // 只有失敗的那個重抓
        Assert.Equal(1, _factory.Origin.CountRequests($"{Garden}-ss.mp3"));
        Assert.Equal(1, _factory.Origin.CountRequests($"{Garden}-l.html")); // 聽力頁已保存，不重抓
    }

    [Fact]
    public async Task 本機檔案被刪掉時下次同步重新下載_不必人工重設()
    {
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);
        File.Delete(Path.Combine(_factory.MediaPath, "audio", "2612", "261210-cloudberry-garden-a.mp3"));
        var gardenId = (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden").Id;
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/lessons/{gardenId}/audio/medium-american", Ct)).StatusCode);

        // 資料庫仍記得這一課「已就緒」（例如備份還原、手動清了媒體資料夾）：下次同步自己發現缺檔並補抓
        await RunAsync(client);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/lessons/{gardenId}/audio/medium-american", Ct)).StatusCode);
        Assert.Equal(2, _factory.Origin.CountRequests($"{Garden}-a.mp3"));
        Assert.Equal(1, _factory.Origin.CountRequests($"{Garden}-s.mp3"));
    }

    [Fact]
    public async Task 已同步過卻沒有主文音檔的課_下次同步自動補上()
    {
        // 正式站的情況：課文、單字、練習都同步好了（單句聽寫音檔也在），媒體狀態卻是「就緒」、音檔記錄與檔案一個都沒有
        var client = await _factory.CreateAdminClientAsync();
        await RunAsync(client);
        var gardenId = (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden").Id;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
            await db.LessonAudios.Where(a => a.LessonId == gardenId).ExecuteDeleteAsync(Ct);
            Assert.Equal(LessonMediaStatus.Ready, (await db.Lessons.SingleAsync(l => l.Id == gardenId, Ct)).MediaStatus);
        }
        foreach (var file in Directory.GetFiles(Path.Combine(_factory.MediaPath, "audio", "2612"), "261210-cloudberry-garden*.mp3"))
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), @"-\d\d\.mp3$") && !file.EndsWith("-sp.mp3", StringComparison.Ordinal)) File.Delete(file);
        }
        Assert.Empty((await AudioAsync(client, gardenId)).Tracks);

        var run = await RunAsync(client);

        Assert.Equal("Succeeded", run.Status);
        var audio = await AudioAsync(client, gardenId);
        Assert.Equal("Ready", audio.Status);
        Assert.Equal(6, audio.Tracks.Count);
        Assert.Equal(5, (await AudioAsync(client, gardenId, 0)).Tracks.Count);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/lessons/{gardenId}/audio/medium-british", Ct)).StatusCode);
        // 只補缺的：單句聽寫音檔已經在，不重抓
        Assert.Equal(1, _factory.Origin.CountRequests($"{Garden}-01.mp3"));
    }

    [Fact]
    public async Task 聽力頁抓不到時同步紀錄有原因_課程仍可讀課文()
    {
        _factory.Origin.FailNext($"{Garden}-l.html", times: 1, HttpStatusCode.NotFound);
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        var failure = Assert.Single(run.Failures);
        Assert.Contains($"聽力頁 {Garden}-l.html", failure.Reason);
        var gardenId = (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden").Id;
        var audio = await AudioAsync(client, gardenId);
        Assert.Equal("Failed", audio.Status);
        Assert.Empty(audio.Tracks);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/lessons/{gardenId}/levels/3", Ct)).StatusCode);
    }

    [Fact]
    public async Task 聽力頁沒有這一課的音檔連結時標示失敗()
    {
        _factory.Origin.Override($"{Garden}-l.html", "<html><body><audio><source src=\"other-lesson.mp3\"></audio></body></html>");
        var client = await _factory.CreateAdminClientAsync();

        var run = await RunAsync(client);

        var failure = Assert.Single(run.Failures);
        Assert.Contains("找不到這一課的音檔連結", failure.Reason);
    }

    [Fact]
    public async Task 重新啟動站台後已下載的音檔仍可播放()
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), "englishnews-tests", Guid.NewGuid().ToString("N"));
        try
        {
            int lessonId;
            var origin = new FakeOriginHandler([FixturesRoot, SupplementRoot]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml");
            using (var first = TestApiFactory.OnExistingData(dataRoot, origin))
            {
                var client = await first.CreateAdminClientAsync();
                await RunAsync(client);
                lessonId = (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden").Id;
            }

            using var restarted = TestApiFactory.OnExistingData(dataRoot);
            var after = await restarted.CreateAdminClientAsync();
            var response = await after.GetAsync($"/api/lessons/{lessonId}/audio/fastest", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Empty(restarted.Origin.Requests); // 完全沒連原站
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dataRoot)) Directory.Delete(dataRoot, recursive: true);
        }
    }
}
