using System.Text.RegularExpressions;

namespace EnglishNews.Core.Members;

/// <summary>成員名稱與 PIN 的格式規則（API 與資料層共用同一份）。</summary>
public static partial class MemberRules
{
    public const int NameMaxLength = 20;
    public const int SettingKeyMaxLength = 50;
    public const int SettingValueMaxLength = 2000;

    [GeneratedRegex(@"^[0-9]{4}$")]
    private static partial Regex PinPattern();

    [GeneratedRegex(@"^[a-zA-Z0-9._-]+$")]
    private static partial Regex SettingKeyPattern();

    /// <summary>PIN 必須剛好是 4 個半形數字（不含全形數字，也不容許前後空白）。</summary>
    public static bool IsValidPin(string? pin) => pin is not null && PinPattern().IsMatch(pin);

    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= NameMaxLength;

    public static bool IsValidSettingKey(string? key) =>
        !string.IsNullOrEmpty(key) && key.Length <= SettingKeyMaxLength && SettingKeyPattern().IsMatch(key);
}
