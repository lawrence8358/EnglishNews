using System.Net;

namespace EnglishNews.Api.Tests.Infrastructure;

/// <summary>
/// 假的原站：不連網，依請求路徑從 <c>Samples/origin</c> 讀取 repo 內的樣本檔回傳；
/// 路徑對應檔案（例如 <c>/sample-page.html</c> → <c>Samples/origin/sample-page.html</c>），找不到就回 404。
/// 後續同步、解析相關的整合測試把樣本檔放進該資料夾即可使用。
/// 樣本沒有原站的 MP3 與圖片（不下載、不散布原站的音檔），所以任何 <c>.mp3</c> 請求都回應樣本資料夾裡的
/// <c>audio/silence.mp3</c>（自製的靜音 MP3），任何 <c>.jpg</c>／<c>.png</c> 請求都回應 <c>images/placeholder.jpg</c>（自製的小圖）。
/// 也可以模擬原站的暫時性失敗（<see cref="FailNext"/>）與讓某個請求卡住（<see cref="Hold"/>）。
/// </summary>
public sealed class FakeOriginHandler : HttpMessageHandler
{
    private readonly string[] _roots;
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);
    private readonly List<Uri> _requests = [];
    private readonly List<(Uri Uri, long Timestamp)> _log = [];

    public TimeProvider Time { get; set; } = TimeProvider.System;
    private readonly Dictionary<string, (int Remaining, HttpStatusCode Status)> _failures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskCompletionSource> _holds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);

    public FakeOriginHandler(string? samplesRoot = null)
    {
        _roots = [samplesRoot ?? Path.Combine(AppContext.BaseDirectory, "Samples", "origin")];
    }

    /// <summary>依序在多個樣本資料夾找檔案，前面的優先（例如虛構樣本優先、手寫補充樣本其次）。</summary>
    public FakeOriginHandler(IEnumerable<string> samplesRoots)
    {
        _roots = [.. samplesRoots];
    }

    /// <summary>讓某個請求路徑改讀樣本資料夾內的另一個檔案（例如 RSS 的 <c>breakingnewsenglish</c> → <c>rss/breakingnewsenglish.xml</c>）。</summary>
    public FakeOriginHandler Alias(string requestPath, string samplePath)
    {
        _aliases[requestPath] = samplePath;
        return this;
    }

    /// <summary>目前為止收到的請求網址，供測試檢查（例如確認沒有重複下載）。</summary>
    public IReadOnlyList<Uri> Requests
    {
        get { lock (_requests) { return [.. _requests]; } }
    }

    /// <summary>收到請求的網址與單調時間戳，與站台共用時鐘，供測試檢查請求間隔。</summary>
    public IReadOnlyList<(Uri Uri, long Timestamp)> RequestLog
    {
        get { lock (_requests) { return [.. _log]; } }
    }

    /// <summary>某個路徑收到的請求次數（路徑不含開頭的 /，例如 <c>2612/261210-slug.html</c>）。</summary>
    public int CountRequests(string path) => Requests.Count(r => PathOf(r) == path);

    /// <summary>讓某個路徑接下來的 <paramref name="times"/> 次請求回傳錯誤（預設 503），模擬原站暫時性失敗。</summary>
    public void FailNext(string path, int times, HttpStatusCode status = HttpStatusCode.ServiceUnavailable)
    {
        lock (_requests) { _failures[path] = (times, status); }
    }

    /// <summary>讓某個路徑的請求卡住，直到呼叫回傳物件的 <c>SetResult()</c> 才回應。</summary>
    public TaskCompletionSource Hold(string path)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_requests) { _holds[path] = gate; }
        return gate;
    }

    /// <summary>讓某個路徑改回傳指定的 HTML（模擬原站改版或頁面內容異常）；傳 null 取消覆寫。</summary>
    public void Override(string path, string? html)
    {
        lock (_requests)
        {
            if (html is null) _overrides.Remove(path);
            else _overrides[path] = html;
        }
    }

    private static string PathOf(Uri uri) => Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("請求缺少網址");
        var relative = PathOf(uri);
        TaskCompletionSource? hold;
        HttpStatusCode? failure = null;
        string? overridden;
        lock (_requests)
        {
            _overrides.TryGetValue(relative, out overridden);
            _requests.Add(uri);
            _log.Add((uri, Time.GetTimestamp()));
            _holds.TryGetValue(relative, out hold);
            if (_failures.TryGetValue(relative, out var pending) && pending.Remaining > 0)
            {
                _failures[relative] = (pending.Remaining - 1, pending.Status);
                failure = pending.Status;
            }
        }

        if (hold is not null) await hold.Task.WaitAsync(cancellationToken);
        if (failure is { } status) return new HttpResponseMessage(status) { RequestMessage = request };
        if (overridden is not null)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(overridden, System.Text.Encoding.UTF8, "text/html"), RequestMessage = request };
        }

        var full = Resolve(_aliases.GetValueOrDefault(relative, relative));
        if (full is null)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
        }

        var bytes = await File.ReadAllBytesAsync(full, cancellationToken);
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes),
            RequestMessage = request,
        };
        response.Content.Headers.ContentType = new(ContentTypeFor(full));
        return response;
    }

    /// <summary>MP3 與圖片的代用檔：找不到同名檔案時，依副檔名回應樣本資料夾裡的代用檔。</summary>
    private static string? PlaceholderFor(string relative) => Path.GetExtension(relative).ToLowerInvariant() switch
    {
        ".mp3" => Path.Combine("audio", "silence.mp3"),
        ".jpg" or ".jpeg" or ".png" => Path.Combine("images", "placeholder.jpg"),
        _ => null,
    };

    private string? Resolve(string relative) =>
        ResolveExact(relative) ?? (PlaceholderFor(relative) is { } placeholder ? ResolveExact(placeholder) : null);

    private string? ResolveExact(string relative)
    {
        foreach (var root in _roots)
        {
            var full = Path.GetFullPath(Path.Combine(root, relative));
            // 擋掉 ../ 逃出樣本資料夾的路徑
            if (full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(full))
            {
                return full;
            }
        }
        return null;
    }

    private static string ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html",
        ".xml" => "application/rss+xml",
        ".js" => "text/javascript",
        ".mp3" => "audio/mpeg",
        ".pdf" => "application/pdf",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        _ => "application/octet-stream",
    };
}
