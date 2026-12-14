using System.Net;
using System.Text;
using EnglishNews.Core.Data;
using EnglishNews.Core.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnglishNews.Core.Source;

/// <summary>抓取原站內容失敗（已用完重試或遇到不可重試的錯誤）。</summary>
public sealed class SourceFetchException(string url, string reason, Exception? inner = null)
    : Exception($"抓取 {url} 失敗：{reason}", inner)
{
    public string Url { get; } = url;
    public string Reason { get; } = reason;

    /// <summary>原站回應的 HTTP 狀態（有回應時才有），例如用來分辨「這一課沒有這一頁」（404）。</summary>
    public HttpStatusCode? Status { get; init; }
}

/// <summary>
/// 來源抓取：對外只提供「取得某網址的內容」。所有對原站的請求都經過這裡，負責
/// 節流（<see cref="OriginThrottle"/>）、暫時性錯誤的指數退避重試、User-Agent（設定在具名 HttpClient），
/// 以及頁面快取：原站頁面抓過一次就保存原始 HTML 到媒體資料夾，之後直接讀本機，不再重抓。
/// </summary>
public sealed class SourceFetcher(
    IHttpClientFactory httpClientFactory,
    OriginThrottle throttle,
    EnglishNewsDbContext db,
    IOptions<EnglishNewsOptions> siteOptions,
    IOptionsMonitor<FetchOptions> fetchOptions,
    TimeProvider time,
    ILogger<SourceFetcher> logger)
{
    private const string RawFolder = "raw";

    /// <summary>保存來源 PDF 等二進位檔；重新解析時只讀本機，不提供給前端下載。</summary>
    public async Task<byte[]> GetFileAsync(string sourcePath, bool savedOnly, CancellationToken ct)
    {
        var root = Path.GetFullPath(Path.Combine(siteOptions.Value.MediaPath, "source"));
        var path = Path.GetFullPath(Path.Combine(root, sourcePath));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new SourceFetchException(sourcePath, "網址路徑不合法");
        if (File.Exists(path)) return await File.ReadAllBytesAsync(path, ct);
        if (savedOnly) throw new SourceFetchException(sourcePath, "沒有保存的來源 PDF");
        var bytes = await GetBytesAsync(new Uri(sourcePath, UriKind.Relative), ct);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 完整下載後才原子替換，避免關閉站台時留下半個 PDF。
        var temporary = path + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, ct);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return bytes;
    }

    /// <summary>
    /// 取得原站頁面（相對於原站網址的路徑，例如 <c>2612/261210-slug.html</c>）。
    /// 已保存過的頁面直接讀本機；否則抓取後保存原始 HTML 並記錄，供日後重新解析。
    /// </summary>
    public async Task<string> GetPageAsync(string sourcePath, CancellationToken cancellationToken)
    {
        sourcePath = sourcePath.TrimStart('/');
        var media = siteOptions.Value.MediaPath;

        var saved = await GetSavedPageAsync(sourcePath, cancellationToken);
        if (saved is not null) return saved;

        var bytes = await GetBytesAsync(new Uri(sourcePath, UriKind.Relative), cancellationToken);

        var localPath = Path.Combine(RawFolder, sourcePath.Replace('/', Path.DirectorySeparatorChar));
        var fullPath = Path.GetFullPath(Path.Combine(media, localPath));
        if (!fullPath.StartsWith(Path.GetFullPath(media) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new SourceFetchException(sourcePath, "網址路徑不合法");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllBytesAsync(fullPath, bytes, cancellationToken);

        var record = await db.RawPages.SingleOrDefaultAsync(p => p.SourcePath == sourcePath, cancellationToken);
        if (record is null)
        {
            record = new RawPage { SourcePath = sourcePath, LocalPath = localPath.Replace(Path.DirectorySeparatorChar, '/') };
            db.RawPages.Add(record);
        }
        record.LocalPath = localPath.Replace(Path.DirectorySeparatorChar, '/');
        record.FetchedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);

        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// 只讀本機保存的原始 HTML，不連原站（重新解析用）；沒有保存過或檔案不見時回傳 null。
    /// </summary>
    public async Task<string?> GetSavedPageAsync(string sourcePath, CancellationToken cancellationToken)
    {
        sourcePath = sourcePath.TrimStart('/');
        var saved = await db.RawPages.AsNoTracking().SingleOrDefaultAsync(p => p.SourcePath == sourcePath, cancellationToken);
        if (saved is null) return null;

        var savedFile = Path.Combine(siteOptions.Value.MediaPath, saved.LocalPath);
        return File.Exists(savedFile) ? await File.ReadAllTextAsync(savedFile, Encoding.UTF8, cancellationToken) : null;
    }

    /// <summary>
    /// 下載原站的檔案（MP3、圖片，路徑相對於原站網址），回傳位元組。同樣經過節流與重試；
    /// 不在這裡快取：呼叫端（<see cref="Media.LessonMediaLoader"/>）自己決定檔案存在本機的哪裡，並依本機檔案判斷要不要下載。
    /// </summary>
    public async Task<byte[]> GetFileAsync(string sourcePath, CancellationToken cancellationToken)
    {
        sourcePath = sourcePath.TrimStart('/');
        return await GetBytesAsync(new Uri(sourcePath, UriKind.Relative), cancellationToken);
    }

    /// <summary>每次都重新抓取、不快取的內容（例如 RSS）。</summary>
    public async Task<string> GetFreshTextAsync(Uri url, CancellationToken cancellationToken) =>
        Encoding.UTF8.GetString(await GetBytesAsync(url, cancellationToken));

    private async Task<byte[]> GetBytesAsync(Uri url, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(OriginHttpClient.Name);
        var options = fetchOptions.CurrentValue;
        var maxAttempts = Math.Max(1, options.MaxAttempts);

        for (var attempt = 1; ; attempt++)
        {
            string reason;
            try
            {
                using var response = await throttle.RunAsync(
                    () => client.GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken),
                    cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadAsByteArrayAsync(cancellationToken);
                }

                reason = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd();
                if (!IsTransient(response.StatusCode)) throw new SourceFetchException(url.ToString(), reason) { Status = response.StatusCode };
            }
            catch (HttpRequestException ex)
            {
                reason = $"連線失敗：{ex.Message}";
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                reason = "請求逾時";
                if (attempt >= maxAttempts) throw new SourceFetchException(url.ToString(), $"{reason}（已嘗試 {attempt} 次）", ex);
            }

            if (attempt >= maxAttempts)
            {
                throw new SourceFetchException(url.ToString(), $"{reason}（已嘗試 {attempt} 次）");
            }

            var delay = options.RetryBaseDelay * Math.Pow(2, attempt - 1);
            logger.LogWarning("抓取 {Url} 第 {Attempt} 次失敗（{Reason}），{Delay} 後重試", url, attempt, reason, delay);
            if (delay > TimeSpan.Zero) await Task.Delay(delay, time, cancellationToken);
        }
    }

    private static bool IsTransient(HttpStatusCode status) =>
        (int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;
}
