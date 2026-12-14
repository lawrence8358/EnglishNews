using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Members.MemberTestHost;

namespace EnglishNews.Api.Tests.Members;

public sealed class MemberAvatarTests : IDisposable
{
    private readonly MemberTestHost _host = new();
    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task 新增成員只輪流分配人物_手選動物不影響預設順序()
    {
        using var browser = _host.NewBrowser();
        var first = await CreateMemberAsync(browser);
        await SignInAsync(browser, first.Id, "1234");
        await browser.PutAsJsonAsync("/api/me/avatar", new ChangeAvatarRequest(23), Ct);
        for (var i = 1; i <= 8; i++)
        {
            var member = await CreateMemberAsync(browser);
            Assert.Equal((first.AvatarIndex + i) % 8, member.AvatarIndex);
        }
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(23)]
    public async Task 本人可換頭像_清單與重新登入都保留(int index)
    {
        var (browser, me) = await _host.SignedInAsync();
        var changed = await browser.PutAsJsonAsync("/api/me/avatar", new ChangeAvatarRequest(index), Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(index, (await changed.Content.ReadFromJsonAsync<MemberDto>(Ct))!.AvatarIndex);
        Assert.Equal(index, (await browser.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct))!.Single(m => m.Id == me.Id).AvatarIndex);
        await browser.DeleteAsync("/api/session", Ct);
        await SignInAsync(browser, me.Id, "1234");
        Assert.Equal(index, (await browser.GetFromJsonAsync<MemberDto>("/api/me", Ct))!.AvatarIndex);
    }

    [Fact]
    public async Task 成員不能幫別人換_管理員可以換且找不到成員回404()
    {
        var (browser, me) = await _host.SignedInAsync();
        var other = await CreateMemberAsync(_host.NewBrowser());
        var denied = await browser.PutAsJsonAsync($"/api/admin/members/{other.Id}/avatar", new ChangeAvatarRequest(8), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(other.AvatarIndex, (await browser.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct))!.Single(m => m.Id == other.Id).AvatarIndex);
        // /me 不接受目標 id，即使夾帶 memberId 也只能更新本人。
        await browser.PutAsJsonAsync("/api/me/avatar", new { avatarIndex = 7, memberId = other.Id }, Ct);
        Assert.Equal(other.AvatarIndex, (await browser.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct))!.Single(m => m.Id == other.Id).AvatarIndex);
        using var admin = _host.NewBrowser();
        Assert.Equal(HttpStatusCode.OK, (await AdminApi.LoginAsync(admin)).StatusCode);
        var changed = await admin.PutAsJsonAsync($"/api/admin/members/{other.Id}/avatar", new ChangeAvatarRequest(23), Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(23, (await changed.Content.ReadFromJsonAsync<MemberDto>(Ct))!.AvatarIndex);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync("/api/admin/members/2147483647/avatar", new ChangeAvatarRequest(0), Ct)).StatusCode);
        Assert.Equal(7, (await browser.GetFromJsonAsync<MemberDto>("/api/me", Ct))!.AvatarIndex);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    [InlineData(2147483647)]
    public async Task 超出範圍不會變更頭像(int index)
    {
        var (browser, me) = await _host.SignedInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PutAsJsonAsync("/api/me/avatar", new ChangeAvatarRequest(index), Ct)).StatusCode);
        using var admin = _host.NewBrowser();
        await AdminApi.LoginAsync(admin);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/admin/members/{me.Id}/avatar", new ChangeAvatarRequest(index), Ct)).StatusCode);
        Assert.Equal(me.AvatarIndex, (await browser.GetFromJsonAsync<MemberDto>("/api/me", Ct))!.AvatarIndex);
    }
}
