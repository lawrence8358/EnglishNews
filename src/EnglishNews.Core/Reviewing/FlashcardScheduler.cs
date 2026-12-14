namespace EnglishNews.Core.Reviewing;

/// <summary>一張單字卡的複習排程狀態。</summary>
public readonly record struct FlashcardSchedule(int Repetitions, int IntervalDays, double EaseFactor, int Lapses, DateTime DueAt);

/// <summary>
/// 單字卡的間隔重複排程：SM-2 的簡化版，只有「記得」與「不記得」兩種作答。
/// <list type="bullet">
/// <item>記得：連續記得第 1 次隔 1 天、第 2 次隔 3 天，之後「上次間隔 × 難度係數」（至少多 1 天）；難度係數不變。</item>
/// <item>不記得：連續次數歸零、間隔歸零，卡片今天馬上再到期（同一次複習裡會再出現）；難度係數降 0.2（下限 1.3），以後的間隔成長變慢。</item>
/// </list>
/// 「天」以 <paramref name="tz"/> 的日曆日計算：記得之後的到期時間是該日的 00:00，所以隔 1 天就是明天一早起整天都到期。
/// 「今天到期」是到期時間早於明天 00:00。
/// </summary>
public static class FlashcardScheduler
{
    public const double InitialEase = 2.5;
    public const double MinEase = 1.3;
    private const double EaseStep = 0.2;

    public static FlashcardSchedule Initial(DateTime nowUtc) => new(0, 0, InitialEase, 0, nowUtc);

    public static FlashcardSchedule Review(FlashcardSchedule card, bool remembered, DateTime nowUtc, TimeZoneInfo tz)
    {
        if (!remembered)
        {
            return new FlashcardSchedule(0, 0, Math.Max(MinEase, Math.Round(card.EaseFactor - EaseStep, 2)), card.Lapses + 1, nowUtc);
        }

        var repetitions = card.Repetitions + 1;
        var interval = repetitions switch
        {
            1 => 1,
            2 => 3,
            _ => Math.Max(card.IntervalDays + 1, (int)Math.Round(card.IntervalDays * card.EaseFactor, MidpointRounding.AwayFromZero)),
        };
        return new FlashcardSchedule(repetitions, interval, card.EaseFactor, card.Lapses, StartOfDay(nowUtc, interval, tz));
    }

    public static FlashcardSchedule Review(FlashcardSchedule card, string rating, DateTime nowUtc, TimeZoneInfo tz)
    {
        if (rating == "again") return Review(card, false, nowUtc, tz);
        var next = Review(card, true, nowUtc, tz);
        var interval = rating switch
        {
            "hard" => Math.Max(1, (int)Math.Round(Math.Max(1, card.IntervalDays) * 1.2)),
            "easy" => Math.Max(7, (int)Math.Round(next.IntervalDays * 1.5)),
            _ => next.IntervalDays,
        };
        return next with { IntervalDays = interval, DueAt = StartOfDay(nowUtc, interval, tz) };
    }

    /// <summary>明天 00:00（<paramref name="tz"/> 的日曆日）：到期時間早於這個時間的卡片就是今天要複習的。</summary>
    public static DateTime EndOfToday(DateTime nowUtc, TimeZoneInfo tz) => StartOfDay(nowUtc, 1, tz);

    /// <summary>今天起算第 <paramref name="daysFromToday"/> 天的 00:00，換成 UTC。</summary>
    private static DateTime StartOfDay(DateTime nowUtc, int daysFromToday, TimeZoneInfo tz)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), tz);
        var midnight = DateTime.SpecifyKind(local.Date.AddDays(daysFromToday), DateTimeKind.Unspecified);
        // 少數時區的日光節約時間在午夜跳過，當天 00:00 不存在：改用 01:00
        if (tz.IsInvalidTime(midnight)) midnight = midnight.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(midnight, tz);
    }
}
