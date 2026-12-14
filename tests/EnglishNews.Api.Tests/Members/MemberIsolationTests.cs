using System.Net;
using System.Net.Http.Json;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Members.MemberTestHost;

namespace EnglishNews.Api.Tests.Members;

/// <summary>個人資料以成員區分：成員 A 寫入的資料，成員 B 讀不到也覆蓋不到。</summary>
public sealed class MemberIsolationTests : IClassFixture<MemberTestHost>
{
    private readonly MemberTestHost _host;

    public MemberIsolationTests(MemberTestHost host) => _host = host;

    [Fact]
    public async Task 成員_A_寫入的個人資料_成員_B_讀不到()
    {
        var (a, _) = await _host.SignedInAsync();
        var (b, _) = await _host.SignedInAsync();

        var put = await a.PutAsJsonAsync("/api/me/settings/reading-speed", new SettingValueRequest("200"), Ct);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        // A 自己讀得到
        Assert.Equal(new SettingDto("reading-speed", "200"), await a.GetFromJsonAsync<SettingDto>("/api/me/settings/reading-speed", Ct));
        // B 讀單筆是 404、讀清單是空的
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync("/api/me/settings/reading-speed", Ct)).StatusCode);
        Assert.Empty((await b.GetFromJsonAsync<List<SettingDto>>("/api/me/settings", Ct))!);
    }

    [Fact]
    public async Task 成員_B_寫同一個鍵_不會覆蓋成員_A_的資料()
    {
        var (a, _) = await _host.SignedInAsync();
        var (b, _) = await _host.SignedInAsync();
        await a.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("dark"), Ct);

        await b.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("light"), Ct);

        Assert.Equal("dark", (await a.GetFromJsonAsync<SettingDto>("/api/me/settings/theme", Ct))!.Value);
        Assert.Equal("light", (await b.GetFromJsonAsync<SettingDto>("/api/me/settings/theme", Ct))!.Value);
        Assert.Equal([new SettingDto("theme", "dark")], await a.GetFromJsonAsync<List<SettingDto>>("/api/me/settings", Ct));
    }

    [Fact]
    public async Task 同一位成員可以更新自己的資料()
    {
        var (a, _) = await _host.SignedInAsync();

        await a.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("dark"), Ct);
        await a.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("light"), Ct);

        Assert.Equal([new SettingDto("theme", "light")], await a.GetFromJsonAsync<List<SettingDto>>("/api/me/settings", Ct));
    }

    [Fact]
    public async Task 切換成員後看到的是該成員自己的資料()
    {
        var (browser, alice) = await _host.SignedInAsync(pin: "1111");
        var bob = await CreateMemberAsync(browser, pin: "2222");
        await browser.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("alice-dark"), Ct);

        await SignInAsync(browser, bob.Id, "2222");
        Assert.Empty((await browser.GetFromJsonAsync<List<SettingDto>>("/api/me/settings", Ct))!);
        await browser.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("bob-light"), Ct);

        await SignInAsync(browser, alice.Id, "1111");
        Assert.Equal("alice-dark", (await browser.GetFromJsonAsync<SettingDto>("/api/me/settings/theme", Ct))!.Value);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("a%2Fb")]
    [InlineData("中文")]
    public async Task 不合法的設定名稱被拒絕(string key)
    {
        var (a, _) = await _host.SignedInAsync();

        var response = await a.PutAsJsonAsync($"/api/me/settings/{key}", new SettingValueRequest("x"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
