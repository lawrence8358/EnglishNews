using System.Net;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Core.Http;
using Microsoft.Extensions.DependencyInjection;

namespace EnglishNews.Api.Tests;

/// <summary>證明測試基礎已能把「假原站」注入站台，並從 repo 內的樣本檔讀取內容（全程不連網）。</summary>
public sealed class FakeOriginTests : IClassFixture<TestApiFactory>
{
    private readonly TestApiFactory _factory;

    public FakeOriginTests(TestApiFactory factory) => _factory = factory;

    [Fact]
    public async Task 站台連原站的_HttpClient_讀到的是樣本檔()
    {
        _ = _factory.CreateClient(); // 啟動主機
        var client = _factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient(OriginHttpClient.Name);

        var response = await client.GetAsync("/not-in-samples.html", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode); // 沒有放在樣本資料夾的路徑一律 404

        response = await client.GetAsync("/sample-page.html", TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("A sample headline", html);
        Assert.Contains(_factory.Origin.Requests, r => r.AbsolutePath == "/sample-page.html");
    }
}
