using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace EnglishNews.Core.Members;

/// <summary>PIN 輸錯後的延遲。獨立成介面，讓測試可以記錄延遲而不必真的等待。</summary>
public interface IPinDelay
{
    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);
}

internal sealed class RealPinDelay : IPinDelay
{
    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
}

/// <summary>PIN 驗證延遲的設定（<c>EnglishNews:PinThrottle</c>）。</summary>
public sealed class PinThrottleOptions
{
    /// <summary>連續輸錯幾次以內不延遲。</summary>
    public int FreeAttempts { get; set; } = 3;

    /// <summary>超過免延遲次數後第一次的延遲；之後每多輸錯一次加倍。</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>延遲上限。</summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// 驗證 PIN 並防止亂試：同一位成員連續輸錯超過 <see cref="PinThrottleOptions.FreeAttempts"/> 次後，
/// 每次驗證前先延遲（逐次加倍、有上限）。只做延遲、不鎖帳號（家用內網）。
/// 同一位成員的驗證會排隊依序處理，所以同時送出一堆請求也不能繞過延遲；輸入正確即歸零。
/// </summary>
public sealed class PinGuard(IPasswordHasher<Member> hasher, IPinDelay delay, IOptions<PinThrottleOptions> options)
{
    private sealed class State
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public int Failures;
    }

    private readonly ConcurrentDictionary<int, State> _states = new();

    public async Task<bool> VerifyAsync(Member member, string? pin, CancellationToken cancellationToken)
    {
        var state = _states.GetOrAdd(member.Id, _ => new State());
        await state.Gate.WaitAsync(cancellationToken);
        try
        {
            var wait = DelayFor(state.Failures);
            if (wait > TimeSpan.Zero)
            {
                await delay.DelayAsync(wait, cancellationToken);
            }

            var ok = MemberRules.IsValidPin(pin)
                && hasher.VerifyHashedPassword(member, member.PinHash, pin!) != PasswordVerificationResult.Failed;

            state.Failures = ok ? 0 : state.Failures + 1;
            return ok;
        }
        finally
        {
            state.Gate.Release();
        }
    }

    /// <summary>成員被刪除後清掉記憶體中的計數。</summary>
    public void Forget(int memberId) => _states.TryRemove(memberId, out _);

    private TimeSpan DelayFor(int failures)
    {
        var o = options.Value;
        var over = failures - o.FreeAttempts;
        if (over < 0) return TimeSpan.Zero;
        var factor = Math.Pow(2, Math.Min(over, 20));
        var ms = Math.Min(o.BaseDelay.TotalMilliseconds * factor, o.MaxDelay.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(ms);
    }
}
