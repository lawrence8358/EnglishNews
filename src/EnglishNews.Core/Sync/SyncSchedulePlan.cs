using System.Globalization;
using System.Text.RegularExpressions;

namespace EnglishNews.Core.Sync;

/// <summary>同步頻率的種類。</summary>
public enum SyncScheduleKind
{
    /// <summary>每天固定的時間點（例如每天 06:00）。</summary>
    Daily,

    /// <summary>每隔幾小時一次，從 00:00 起算整點對齊（例如每 6 小時：00、06、12、18 點）。</summary>
    EveryHours,

    /// <summary>無法用上面兩種表示的 cron（只可能來自設定檔），畫面只讀、不能在管理頁編輯。</summary>
    Custom,
}

/// <summary>
/// 同步頻率：管理頁編輯的是 <see cref="Daily"/> 或 <see cref="EveryHours"/>，
/// 排程元件實際使用的是由它產生的 Quartz cron 運算式（<see cref="Cron"/>）。
/// </summary>
public sealed partial record SyncSchedulePlan
{
    /// <summary>每隔幾小時可選的值（都能整除 24，才會每天固定在同樣的整點）。</summary>
    public static readonly IReadOnlyList<int> AllowedEveryHours = [1, 2, 3, 4, 6, 8, 12];

    public SyncScheduleKind Kind { get; }

    /// <summary>每天的時間點（只有 <see cref="SyncScheduleKind.Daily"/> 有值）。</summary>
    public TimeOnly? Time { get; }

    /// <summary>間隔小時數（只有 <see cref="SyncScheduleKind.EveryHours"/> 有值）。</summary>
    public int? EveryHours { get; }

    /// <summary>Quartz cron 運算式（秒 分 時 日 月 星期）。</summary>
    public string Cron { get; }

    private SyncSchedulePlan(SyncScheduleKind kind, TimeOnly? time, int? everyHours, string cron)
    {
        Kind = kind;
        Time = time;
        EveryHours = everyHours;
        Cron = cron;
    }

    public static SyncSchedulePlan Daily(TimeOnly time) =>
        new(SyncScheduleKind.Daily, new TimeOnly(time.Hour, time.Minute), null, $"0 {time.Minute} {time.Hour} * * ?");

    public static SyncSchedulePlan Hourly(int everyHours) =>
        AllowedEveryHours.Contains(everyHours)
            ? new(SyncScheduleKind.EveryHours, null, everyHours, $"0 0 0/{everyHours} * * ?")
            : throw new ArgumentOutOfRangeException(nameof(everyHours), everyHours, "不支援的間隔小時數");

    /// <summary>由 cron 還原成管理頁看得懂的頻率；不是這兩種樣式的 cron 當成 <see cref="SyncScheduleKind.Custom"/>。</summary>
    public static SyncSchedulePlan FromCron(string cron)
    {
        var daily = DailyCron().Match(cron);
        if (daily.Success
            && int.Parse(daily.Groups["h"].Value, CultureInfo.InvariantCulture) is var h and < 24
            && int.Parse(daily.Groups["m"].Value, CultureInfo.InvariantCulture) is var m and < 60)
        {
            return Daily(new TimeOnly(h, m));
        }

        var hourly = HourlyCron().Match(cron);
        if (hourly.Success && int.Parse(hourly.Groups["n"].Value, CultureInfo.InvariantCulture) is var n && AllowedEveryHours.Contains(n))
        {
            return Hourly(n);
        }

        return new SyncSchedulePlan(SyncScheduleKind.Custom, null, null, cron);
    }

    /// <summary>
    /// 驗證並建立管理頁送來的頻率。<paramref name="kind"/> 為 <c>Daily</c>（要有 <paramref name="time"/>，格式 HH:mm）
    /// 或 <c>EveryHours</c>（要有 <paramref name="everyHours"/>）。不合法時回傳 false 與給使用者看的原因。
    /// </summary>
    public static bool TryCreate(string? kind, string? time, int? everyHours, out SyncSchedulePlan plan, out string error)
    {
        plan = null!;
        error = string.Empty;

        if (string.Equals(kind, nameof(SyncScheduleKind.Daily), StringComparison.OrdinalIgnoreCase))
        {
            if (!TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                error = "請輸入每天同步的時間，格式為 HH:mm（例如 06:00）";
                return false;
            }
            plan = Daily(parsed);
            return true;
        }

        if (string.Equals(kind, nameof(SyncScheduleKind.EveryHours), StringComparison.OrdinalIgnoreCase))
        {
            if (everyHours is not { } hours || !AllowedEveryHours.Contains(hours))
            {
                error = $"間隔小時數只能是 {string.Join("、", AllowedEveryHours)}";
                return false;
            }
            plan = Hourly(hours);
            return true;
        }

        error = "頻率種類只能是 Daily（每天固定時間）或 EveryHours（每隔幾小時）";
        return false;
    }

    /// <summary>資料庫保存用的字串，例如 <c>Daily 06:00</c>、<c>EveryHours 6</c>、<c>Custom 0 0 6 ? * MON</c>。</summary>
    public string Serialize() => Kind switch
    {
        SyncScheduleKind.Daily => $"Daily {Time:HH:mm}",
        SyncScheduleKind.EveryHours => $"EveryHours {EveryHours}",
        _ => $"Custom {Cron}",
    };

    public static SyncSchedulePlan? Deserialize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(' ', 2);
        if (parts.Length != 2) return null;
        return parts[0] switch
        {
            nameof(SyncScheduleKind.Daily) when TimeOnly.TryParseExact(parts[1], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) => Daily(t),
            nameof(SyncScheduleKind.EveryHours) when int.TryParse(parts[1], CultureInfo.InvariantCulture, out var n) && AllowedEveryHours.Contains(n) => Hourly(n),
            nameof(SyncScheduleKind.Custom) => new SyncSchedulePlan(SyncScheduleKind.Custom, null, null, parts[1]),
            _ => null,
        };
    }

    [GeneratedRegex(@"^0 (?<m>\d{1,2}) (?<h>\d{1,2}) \* \* \?$")]
    private static partial Regex DailyCron();

    [GeneratedRegex(@"^0 0 0/(?<n>\d{1,2}) \* \* \?$")]
    private static partial Regex HourlyCron();
}
