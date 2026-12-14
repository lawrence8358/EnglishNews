using EnglishNews.Core.Members;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace EnglishNews.Core.Admins;

/// <summary>
/// 驗證管理員密碼並防止亂試：連續輸錯超過免延遲次數後，每次驗證前先延遲（逐次加倍、有上限），
/// 規則與家人 PIN 相同（<see cref="PinThrottleOptions"/>、<see cref="IPinDelay"/>）。
/// 系統只有一位管理員，所以不分帳號，所有輸錯（包含帳號打錯）共用同一個計數；
/// 驗證會排隊依序處理，同時送出一堆請求也不能繞過延遲；輸入正確即歸零。
/// </summary>
public sealed class AdminPasswordGuard(IPasswordHasher<Admin> hasher, IPinDelay delay, IOptions<PinThrottleOptions> options)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _failures;

    /// <summary>驗證帳號與密碼；<paramref name="admin"/> 為 null（還沒設定管理員）一律失敗。</summary>
    public async Task<bool> VerifyAsync(Admin? admin, string? username, string? password, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var wait = DelayFor(_failures);
            if (wait > TimeSpan.Zero) await delay.DelayAsync(wait, cancellationToken);

            var ok = admin is not null
                && string.Equals(admin.Username, username, StringComparison.OrdinalIgnoreCase)
                && VerifyPassword(admin, password);

            _failures = ok ? 0 : _failures + 1;
            return ok;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>只驗證密碼（已登入的管理員改密碼時確認舊密碼），同樣受延遲保護。</summary>
    public Task<bool> VerifyPasswordAsync(Admin admin, string? password, CancellationToken cancellationToken) =>
        VerifyAsync(admin, admin.Username, password, cancellationToken);

    private bool VerifyPassword(Admin admin, string? password) =>
        !string.IsNullOrEmpty(password)
        && hasher.VerifyHashedPassword(admin, admin.PasswordHash, password) != PasswordVerificationResult.Failed;

    private TimeSpan DelayFor(int failures)
    {
        var o = options.Value;
        var over = failures - o.FreeAttempts;
        if (over < 0) return TimeSpan.Zero;
        var factor = Math.Pow(2, Math.Min(over, 20));
        return TimeSpan.FromMilliseconds(Math.Min(o.BaseDelay.TotalMilliseconds * factor, o.MaxDelay.TotalMilliseconds));
    }
}
