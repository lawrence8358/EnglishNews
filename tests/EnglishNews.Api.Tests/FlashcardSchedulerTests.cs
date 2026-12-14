using EnglishNews.Core.Reviewing;

namespace EnglishNews.Api.Tests;

/// <summary>單字卡間隔重複演算法（SM-2 簡化版）的單元測試：時間與時區都由測試給定，不依賴主機的時鐘。</summary>
public sealed class FlashcardSchedulerTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 10, 30, 0, DateTimeKind.Utc);
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    [Fact]
    public void 四段評分保留原排程且難與簡單提供不同間隔()
    {
        var card = Remember(Remember(FlashcardScheduler.Initial(Now)));
        var hard = FlashcardScheduler.Review(card, "hard", Now, Utc);
        var good = FlashcardScheduler.Review(card, "good", Now, Utc);
        var easy = FlashcardScheduler.Review(card, "easy", Now, Utc);
        Assert.True(hard.IntervalDays < good.IntervalDays);
        Assert.True(good.IntervalDays < easy.IntervalDays);
        Assert.Equal(Remember(card), good);
        Assert.Equal(Forget(card), FlashcardScheduler.Review(card, "again", Now, Utc));
        Assert.Equal(Now.Date.AddDays(easy.IntervalDays), easy.DueAt);
    }

    private static FlashcardSchedule Remember(FlashcardSchedule s, DateTime? now = null) => FlashcardScheduler.Review(s, true, now ?? Now, Utc);
    private static FlashcardSchedule Forget(FlashcardSchedule s, DateTime? now = null) => FlashcardScheduler.Review(s, false, now ?? Now, Utc);

    [Fact]
    public void 連續記得時間隔依序是_1天_3天_再乘以難度係數()
    {
        var card = FlashcardScheduler.Initial(Now);
        var intervals = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            card = Remember(card);
            intervals.Add(card.IntervalDays);
        }

        // 1、3，之後 3×2.5=8（7.5 進位）、8×2.5=20、20×2.5=50
        Assert.Equal([1, 3, 8, 20, 50], intervals);
        Assert.Equal(5, card.Repetitions);
        Assert.Equal(FlashcardScheduler.InitialEase, card.EaseFactor);
    }

    [Fact]
    public void 記得之後的到期時間是那一天的凌晨_當天到期的判斷以日曆日為準()
    {
        var card = Remember(FlashcardScheduler.Initial(Now));

        Assert.Equal(new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc), card.DueAt);
        // 今天（12/13）24:00 之前到期才算今天要複習：明天 00:00 到期的卡今天不出現
        Assert.True(card.DueAt >= FlashcardScheduler.EndOfToday(Now, Utc));
        Assert.True(card.DueAt < FlashcardScheduler.EndOfToday(Now.AddDays(1), Utc));
    }

    [Fact]
    public void 不記得會把連續次數與間隔歸零_馬上到期_並降低難度係數()
    {
        var learned = Remember(Remember(Remember(FlashcardScheduler.Initial(Now))));
        Assert.Equal(8, learned.IntervalDays);

        var forgotten = Forget(learned);

        Assert.Equal(0, forgotten.IntervalDays);
        Assert.Equal(0, forgotten.Repetitions);
        Assert.Equal(1, forgotten.Lapses);
        Assert.Equal(2.3, forgotten.EaseFactor);
        Assert.Equal(Now, forgotten.DueAt);
        Assert.True(forgotten.DueAt < FlashcardScheduler.EndOfToday(Now, Utc)); // 今天馬上再出現
        Assert.True(forgotten.DueAt < learned.DueAt); // 比原本更早到期
    }

    [Fact]
    public void 忘記後重新累積_間隔比沒忘記過的短()
    {
        var steady = FlashcardScheduler.Initial(Now);
        var lapsed = FlashcardScheduler.Initial(Now);
        for (var i = 0; i < 3; i++) steady = Remember(steady);
        lapsed = Remember(lapsed);
        lapsed = Forget(lapsed);
        for (var i = 0; i < 3; i++) lapsed = Remember(lapsed);

        // steady：1、3、8；lapsed 忘記一次：1、3、再乘以 2.3 → 7
        Assert.Equal(7, lapsed.IntervalDays);
        Assert.True(lapsed.IntervalDays < steady.IntervalDays);
    }

    [Fact]
    public void 難度係數有下限_不會無限降低()
    {
        var card = FlashcardScheduler.Initial(Now);
        for (var i = 0; i < 20; i++) card = Forget(card);

        Assert.Equal(FlashcardScheduler.MinEase, card.EaseFactor);
        Assert.Equal(20, card.Lapses);
        // 難度係數很低時，間隔每次至少多 1 天，不會停在原地
        var next = Remember(Remember(Remember(card)));
        Assert.Equal(4, next.IntervalDays);
    }

    [Fact]
    public void 日曆日依指定時區計算_台北時間的深夜記得_明天是台北的明天()
    {
        var taipei = TimeZoneInfo.CreateCustomTimeZone("test-taipei", TimeSpan.FromHours(8), "Taipei", "Taipei");
        var lateNight = new DateTime(2026, 12, 13, 17, 0, 0, DateTimeKind.Utc); // 台北 12/14 01:00

        var card = FlashcardScheduler.Review(FlashcardScheduler.Initial(lateNight), true, lateNight, taipei);

        Assert.Equal(new DateTime(2026, 12, 14, 16, 0, 0, DateTimeKind.Utc), card.DueAt); // 台北 12/15 00:00
        Assert.Equal(new DateTime(2026, 12, 14, 16, 0, 0, DateTimeKind.Utc), FlashcardScheduler.EndOfToday(lateNight, taipei));
    }
}
