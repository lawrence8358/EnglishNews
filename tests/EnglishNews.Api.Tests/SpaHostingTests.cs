using System.Net;
using EnglishNews.Api.Tests.Infrastructure;

namespace EnglishNews.Api.Tests;

/// <summary>同站台結構：同一個 origin 提供前端靜態檔（含 SPA fallback）與 /api。</summary>
public sealed class SpaHostingTests : IClassFixture<TestApiFactory>
{
    private readonly TestApiFactory _factory;

    public SpaHostingTests(TestApiFactory factory) => _factory = factory;

    [Theory]
    [InlineData("/")]
    [InlineData("/lessons")]
    [InlineData("/lessons/2026-12-10/level-3")]
    [InlineData("/admin/sync")]
    public async Task 前端路由直接開啟會拿到_index_html(string path)
    {
        var response = await _factory.CreateClient().GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TestApiFactory.IndexHtml, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task 不存在的_API_路徑回_404而不是前端頁面()
    {
        var response = await _factory.CreateClient().GetAsync("/api/does-not-exist", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task 不存在的靜態檔回_404()
    {
        var response = await _factory.CreateClient().GetAsync("/assets/missing.js", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
