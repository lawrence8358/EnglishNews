using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 單字卡間隔重複複習（#18）：只出今天到期的卡、答「記得」延長間隔、答「不記得」縮短並今天再出現，各成員分開。
/// 時間由測試控制（UTC 時區），假原站讀虛構樣本 <c>tests/fixtures/source-site</c>。
/// </summary>
public sealed class FlashcardReviewTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        // HttpClient 的 cookie 容器使用真實時間，起點放在明天，避免固定日期的管理員 cookie 已過期。
        public DateTimeOffset Now { get; set; } = new(DateTime.UtcNow.Date.AddDays(1).AddHours(10), TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private readonly Clock _clock = new();
    private readonly TestApiFactory _baseFactory = new()
    {
        Origin = new FakeOriginHandler([
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
            Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
        ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
    };
    private readonly WebApplicationFactory<Program> _factory;
    private int _lessonId;

    public FlashcardReviewTests()
    {
        _factory = _baseFactory.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock))));
    }

    public void Dispose()
    {
        _factory.Dispose();
        _baseFactory.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<int> LessonAsync()
    {
        if (_lessonId != 0) return _lessonId;
        using var admin = await _baseFactory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
        return _lessonId = (await LessonsAsync(admin)).Single(l => l.Slug == "cloudberry-garden").Id;
    }

    // 新增成員需要管理員（#49）：由 CreateMemberClientAsync 代為新增並以 PIN 進入
    private Task<HttpClient> MemberAsync() => _factory.CreateMemberClientAsync();

    private async Task<FlashcardResponse> AddAsync(HttpClient client, string word)
    {
        var response = await client.PostAsJsonAsync($"/api/me/lessons/{await LessonAsync()}/flashcards", new AddFlashcardRequest(word), Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<FlashcardResponse>(Ct))!;
    }

    private static async Task<FlashcardReviewResponse> ReviewAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<FlashcardReviewResponse>("/api/me/flashcards/review", Ct))!;

    private static async Task<FlashcardReviewResult> AnswerAsync(HttpClient client, int cardId, bool remembered)
    {
        var response = await client.PostAsJsonAsync($"/api/me/flashcards/{cardId}/review", new ReviewFlashcardRequest(remembered), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<FlashcardReviewResult>(Ct))!;
    }

    [Fact]
    public async Task 四段評分預告間隔與實際儲存相符且拒絕未知評分()
    {
        using var client = await MemberAsync();
        var card = await AddAsync(client, "journal");
        var review = await ReviewAsync(client);
        Assert.Equal(7, review.Intervals![card.Id]["easy"]);
        var invalid = await client.PostAsJsonAsync($"/api/me/flashcards/{card.Id}/review", new ReviewFlashcardRequest(Rating: "unknown"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var response = await client.PostAsJsonAsync($"/api/me/flashcards/{card.Id}/review", new ReviewFlashcardRequest(Rating: "easy"), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<FlashcardReviewResult>(Ct))!;
        Assert.Equal(review.Intervals[card.Id]["easy"], result.Card.IntervalDays);
        Assert.False(result.DueToday);
    }

    [Fact]
    public async Task 新加入的單字卡馬上到期_沒有任何卡時回傳空清單與沒有下次到期時間()
    {
        using var client = await MemberAsync();
        var empty = await ReviewAsync(client);
        Assert.Equal(0, empty.DueCount);
        Assert.Equal(0, empty.TotalCount);
        Assert.Null(empty.NextDueAt);
        Assert.Empty(empty.Cards);

        var card = await AddAsync(client, "journal");
        Assert.Equal(_clock.Now.UtcDateTime, card.DueAt);
        Assert.Equal(0, card.IntervalDays);

        var review = await ReviewAsync(client);
        Assert.Equal(1, review.DueCount);
        Assert.Equal([card.Id], review.Cards.Select(c => c.Id));
        Assert.Equal("journal", review.Cards[0].Word);
        Assert.False(string.IsNullOrEmpty(review.Cards[0].Definition));
    }

    [Fact]
    public async Task 答記得會延長間隔_答不記得會縮短並今天再到期()
    {
        using var client = await MemberAsync();
        var card = await AddAsync(client, "journal");

        // 連續記得：間隔 1 → 3 → 8 天，到期時間一次比一次晚
        var intervals = new List<int>();
        var dueAt = new List<DateTime>();
        for (var i = 0; i < 3; i++)
        {
            var result = await AnswerAsync(client, card.Id, remembered: true);
            intervals.Add(result.Card.IntervalDays);
            dueAt.Add(result.Card.DueAt);
            Assert.False(result.DueToday);
            Assert.NotNull(result.Card.LastReviewedAt);
            _clock.Now = new DateTimeOffset(result.Card.DueAt, TimeSpan.Zero).AddHours(9); // 到期那天再複習
        }
        Assert.Equal([1, 3, 8], intervals);
        Assert.Equal(dueAt.Order(), dueAt);

        // 不記得：間隔縮回 0、連續次數歸零、馬上到期（今天會再出現）
        var forgotten = await AnswerAsync(client, card.Id, remembered: false);
        Assert.Equal(0, forgotten.Card.IntervalDays);
        Assert.Equal(0, forgotten.Card.Repetitions);
        Assert.Equal(1, forgotten.Card.Lapses);
        Assert.True(forgotten.DueToday);
        Assert.Equal(_clock.Now.UtcDateTime, forgotten.Card.DueAt);
        Assert.Equal(1, (await ReviewAsync(client)).DueCount);

        // 再記得時從頭開始：隔 1 天
        Assert.Equal(1, (await AnswerAsync(client, card.Id, remembered: true)).Card.IntervalDays);
    }

    [Fact]
    public async Task 只顯示今天到期的卡_沒有到期時給下次到期時間_隔天又出現()
    {
        using var client = await MemberAsync();
        var first = await AddAsync(client, "journal");
        var second = await AddAsync(client, "harvest");
        var third = await AddAsync(client, "covered");
        Assert.Equal(3, (await ReviewAsync(client)).DueCount);

        // journal 記得（隔 1 天）、harvest 記得兩次（隔 3 天）；covered 今天還沒複習
        await AnswerAsync(client, first.Id, true);
        var secondDone = await AnswerAsync(client, second.Id, true);
        _clock.Now = new DateTimeOffset(secondDone.Card.DueAt, TimeSpan.Zero).AddHours(9);
        var secondAgain = await AnswerAsync(client, second.Id, true);
        Assert.Equal(3, secondAgain.Card.IntervalDays);

        // 現在是 harvest 到期當天：journal 也到期（隔 1 天），harvest 是新的隔 3 天
        var today = await ReviewAsync(client);
        Assert.Equal(3, today.TotalCount);
        Assert.Equal(2, today.DueCount);
        Assert.Equal(new[] { first.Id, third.Id }.Order(), today.Cards.Select(c => c.Id).Order());
        Assert.DoesNotContain(today.Cards, c => c.Id == second.Id);
        Assert.Null(today.NextDueAt);

        // 全部答完後沒有到期的卡：明確回報下次到期時間（最近的一張）
        foreach (var card in today.Cards) await AnswerAsync(client, card.Id, true);
        var done = await ReviewAsync(client);
        Assert.Equal(0, done.DueCount);
        Assert.Empty(done.Cards);
        Assert.Equal(3, done.TotalCount);
        var tomorrow = _clock.Now.UtcDateTime.Date.AddDays(1);
        Assert.Equal(tomorrow, done.NextDueAt);

        // 時間走到隔天：隔 1 天的 covered 又出現，其他兩張還沒到期
        _clock.Now = new DateTimeOffset(tomorrow, TimeSpan.Zero).AddHours(8);
        var nextDay = await ReviewAsync(client);
        Assert.Equal([third.Id], nextDay.Cards.Select(c => c.Id));
    }

    [Fact]
    public async Task 複習依成員區分_別人的卡不會出現也不能作答()
    {
        using var alice = await MemberAsync();
        using var bob = await MemberAsync();
        var aliceCard = await AddAsync(alice, "journal");
        var bobCard = await AddAsync(bob, "journal");

        await AnswerAsync(alice, aliceCard.Id, true);

        // Bob 的同一個字不受 Alice 作答影響，仍然到期且間隔為 0
        var bobReview = await ReviewAsync(bob);
        Assert.Equal([bobCard.Id], bobReview.Cards.Select(c => c.Id));
        Assert.Equal(0, bobReview.Cards[0].IntervalDays);
        Assert.Equal(0, (await ReviewAsync(alice)).DueCount);

        // 用別人的卡 id 作答：找不到（不透露卡片存在），也不會改到對方的排程
        var cross = await bob.PostAsJsonAsync($"/api/me/flashcards/{aliceCard.Id}/review", new ReviewFlashcardRequest(true), Ct);
        Assert.Equal(HttpStatusCode.NotFound, cross.StatusCode);
        Assert.Equal(0, (await ReviewAsync(alice)).DueCount);
        Assert.Equal(1, (await ReviewAsync(bob)).DueCount);
    }

    [Fact]
    public async Task 沒有指定記得與否_或卡片不存在_或沒有成員身分時回傳對應錯誤()
    {
        using var client = await MemberAsync();
        var card = await AddAsync(client, "journal");

        var missing = await client.PostAsJsonAsync($"/api/me/flashcards/{card.Id}/review", new ReviewFlashcardRequest(null), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("invalid-review", (await missing.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);

        var unknown = await client.PostAsJsonAsync("/api/me/flashcards/99999/review", new ReviewFlashcardRequest(true), Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/flashcards/review", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync($"/api/me/flashcards/{card.Id}/review", new ReviewFlashcardRequest(true), Ct)).StatusCode);

        // 這張卡的排程沒有被改
        Assert.Equal(0, (await ReviewAsync(client)).Cards.Single().IntervalDays);
    }

    [Fact]
    public async Task 複習作答會算進學習統計_連續天數與正確率_依成員分開()
    {
        using var alice = await MemberAsync();
        using var bob = await MemberAsync();
        var first = await AddAsync(alice, "journal");
        var second = await AddAsync(alice, "harvest");
        var third = await AddAsync(alice, "covered");
        await AddAsync(bob, "journal");

        var before = (await alice.GetFromJsonAsync<LearningStatsResponse>("/api/me/stats", Ct))!;
        Assert.Equal(0, before.StreakDays);
        Assert.Null(before.OverallAccuracy);

        // 記得 2 次、不記得 1 次：3 次作答、答對 2 次 → 66.7%
        await AnswerAsync(alice, first.Id, true);
        await AnswerAsync(alice, second.Id, true);
        await AnswerAsync(alice, third.Id, false);

        var stats = (await alice.GetFromJsonAsync<LearningStatsResponse>("/api/me/stats", Ct))!;
        Assert.Equal(1, stats.StreakDays);
        Assert.Equal(66.7, stats.OverallAccuracy);
        Assert.Equal(66.7, stats.RecentAccuracy);

        // Bob 沒有複習：不受 Alice 影響
        var bobStats = (await bob.GetFromJsonAsync<LearningStatsResponse>("/api/me/stats", Ct))!;
        Assert.Equal(0, bobStats.StreakDays);
        Assert.Null(bobStats.OverallAccuracy);

        // 隔天再複習：連續天數累加
        _clock.Now = _clock.Now.AddDays(1);
        await AnswerAsync(alice, third.Id, true);
        Assert.Equal(2, (await alice.GetFromJsonAsync<LearningStatsResponse>("/api/me/stats", Ct))!.StreakDays);
    }
}
