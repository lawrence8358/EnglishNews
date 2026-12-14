namespace EnglishNews.Core.Members;

/// <summary>
/// 家庭成員。所有個人學習資料（收藏、進度、作答、錯題、單字卡、筆記…）都以成員為鍵，
/// 掛在成員底下；刪除成員時連同個人資料一併刪除（資料庫層級 cascade）。
/// </summary>
public sealed class Member
{
    public int Id { get; set; }

    /// <summary>顯示名稱（不分大小寫，不可重複）。</summary>
    public required string Name { get; set; }

    /// <summary>PIN 的加鹽雜湊（ASP.NET Core Identity PasswordHasher 格式），絕不儲存明碼。</summary>
    public required string PinHash { get; set; }

    /// <summary>
    /// 安全戳記：修改 PIN 時換新。登入 cookie 內帶著簽發時的戳記，
    /// 戳記不符的舊 cookie 一律失效，所以 PIN 外流後換 PIN，其他裝置上的舊登入也會被踢掉。
    /// </summary>
    public required string SecurityStamp { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>本機頭像索引（0–23），建立時僅在人物頭像間輪流分配並保存。</summary>
    public int AvatarIndex { get; set; }

    public const int AvatarCount = 24;
    public const int DefaultAvatarCount = 8;

    public List<MemberSetting> Settings { get; set; } = [];
}

/// <summary>
/// 成員的個人設定（鍵值）。這是「以成員為鍵的個人資料」的基礎範例：
/// 之後的收藏、進度等個人資料表照同一個模式，用 <c>MemberId</c> 外鍵掛在成員下，
/// 並透過 <c>/api/me</c> 端點群組（需通過 PIN 驗證）存取。
/// </summary>
public sealed class MemberSetting
{
    public int MemberId { get; set; }
    public Member? Member { get; set; }

    public required string Key { get; set; }
    public string Value { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
}
