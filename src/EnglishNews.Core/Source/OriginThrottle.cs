using Microsoft.Extensions.Options;

namespace EnglishNews.Core.Source;

/// <summary>
/// 全站共用的請求節流：對原站的請求一次只發一個，且上次請求完成到下次開始至少間隔
/// <see cref="FetchOptions.RequestInterval"/>（含重試）。單例，讓同一個行程內所有抓取共用同一個節奏。
/// </summary>
public sealed class OriginThrottle(IOptionsMonitor<FetchOptions> options, TimeProvider time)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long? _lastCompletedTimestamp;

    /// <summary>等到可以發下一個請求後執行 <paramref name="send"/>。</summary>
    public async Task<T> RunAsync<T>(Func<Task<T>> send, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var interval = options.CurrentValue.RequestInterval;
            if (_lastCompletedTimestamp is { } last && interval > TimeSpan.Zero)
            {
                var wait = interval - time.GetElapsedTime(last);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, time, cancellationToken);
            }
            try
            {
                return await send();
            }
            finally
            {
                // HttpClient 管線與執行緒排程可能延後實際送出；從完成時計算，避免下次請求追趕而縮短間隔。
                _lastCompletedTimestamp = time.GetTimestamp();
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
