using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Web.Api;

namespace EnglishNews.Api.Tests;

public sealed class HealthEndpointTests : IClassFixture<TestApiFactory>
{
    private readonly TestApiFactory _factory;

    public HealthEndpointTests(TestApiFactory factory) => _factory = factory;

    [Fact]
    public async Task 健康檢查回報_API_資料庫與排程都正常()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        Assert.Equal("ok", body.Status);
        Assert.Equal("ok", body.Database);
        Assert.Equal("running", body.Worker);
        Assert.False(string.IsNullOrWhiteSpace(body.Version));
    }

    [Fact]
    public async Task 啟動時依設定建立資料庫並自動套用_migration()
    {
        // 觸發主機啟動（啟動流程會建立資料夾並套用 migration）
        _ = _factory.CreateClient();

        Assert.True(File.Exists(_factory.DatabasePath), "資料庫檔案應建立在設定指定的路徑");
        Assert.True(Directory.Exists(_factory.MediaPath), "媒體資料夾應建立在設定指定的路徑");

        // 健康檢查的 database=ok 代表連得上且沒有待套用的 migration
        var client = _factory.CreateClient();
        var body = await client.GetFromJsonAsync<HealthResponse>("/api/health", TestContext.Current.CancellationToken);
        Assert.Equal("ok", body!.Database);
    }
}
