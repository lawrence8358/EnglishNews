using System.Text.RegularExpressions;

namespace EnglishNews.Core.Admins;

/// <summary>
/// 系統管理員（主人）。和家庭成員是兩種分開的身分：沒有學習進度，只負責管理功能
/// （協助家人重設 PIN、排程管理）。系統只會有一位管理員，第一次進站時設定。
/// </summary>
public sealed class Admin
{
    /// <summary>固定為 1：用主鍵保證資料庫裡最多只有一位管理員（同時送出兩次首次設定，後來的會被擋下）。</summary>
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    /// <summary>登入帳號（不分大小寫比對）。</summary>
    public required string Username { get; set; }

    /// <summary>密碼的加鹽雜湊（ASP.NET Core Identity PasswordHasher 格式），絕不儲存明碼。</summary>
    public required string PasswordHash { get; set; }

    /// <summary>安全戳記：改密碼或指令重設密碼時換新，其他裝置上的舊登入立即失效。</summary>
    public required string SecurityStamp { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>管理員帳號與密碼的格式規則（API 與重設指令共用同一份）。</summary>
public static partial class AdminRules
{
    public const int UsernameMaxLength = 30;
    public const int PasswordMinLength = 8;
    public const int PasswordMaxLength = 128;

    [GeneratedRegex(@"^[a-zA-Z0-9._-]+$")]
    private static partial Regex UsernamePattern();

    /// <summary>帳號：1～30 個英數字、點、底線或連字號。</summary>
    public static bool IsValidUsername(string? username) =>
        !string.IsNullOrEmpty(username) && username.Length <= UsernameMaxLength && UsernamePattern().IsMatch(username);

    /// <summary>密碼：至少 8 個字元（最多 128），不容許只有空白。</summary>
    public static bool IsValidPassword(string? password) =>
        password is { Length: >= PasswordMinLength and <= PasswordMaxLength } && !string.IsNullOrWhiteSpace(password);
}
