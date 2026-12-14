using System.Net;
using System.Net.Http.Json;
using EnglishNews.Core.Members;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.Identity;
using static EnglishNews.Api.Tests.Members.MemberTestHost;

namespace EnglishNews.Api.Tests.Members;

/// <summary>新增成員、PIN 規則、PIN 只存雜湊、改名、改 PIN、刪除。</summary>
public sealed class MemberAccountTests : IClassFixture<MemberTestHost>
{
    private readonly MemberTestHost _host;

    public MemberAccountTests(MemberTestHost host) => _host = host;

    [Fact]
    public async Task 頭像輪流分配並存入資料庫_重新登入維持一致()
    {
        using var client = _host.NewBrowser();
        var first = await CreateMemberAsync(client);
        var second = await CreateMemberAsync(client);
        var third = await CreateMemberAsync(client);
        Assert.InRange(first.AvatarIndex, 0, 7);
        Assert.Equal((first.AvatarIndex + 1) % 8, second.AvatarIndex);
        Assert.Equal((second.AvatarIndex + 1) % 8, third.AvatarIndex);
        var stored = _host.Query($"SELECT AvatarIndex FROM Members WHERE Id = {second.Id}", r => r.GetInt32(0));
        Assert.Equal(second.AvatarIndex, Assert.Single(stored));
        var response = await SignInAsync(client, second.Id, "1234");
        Assert.Equal(second, await response.Content.ReadFromJsonAsync<MemberDto>(Ct));
        using var another = _host.NewBrowser();
        Assert.Contains(second, (await another.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct))!);
    }

    [Fact]
    public async Task 可以新增成員並出現在成員清單_清單不含_PIN()
    {
        var client = _host.NewBrowser();
        var name = UniqueName("小明");

        var created = await CreateMemberAsync(client, name, "0420");

        // 成員清單不需要身分（進站要先選成員），只有顯示資料，不含 PIN
        var raw = await client.GetStringAsync("/api/members", Ct);
        Assert.Contains(name, raw);
        Assert.DoesNotContain("pin", raw, StringComparison.OrdinalIgnoreCase);
        var members = await client.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct);
        Assert.Contains(created, members!);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("abcd")]
    [InlineData("12 4")]
    [InlineData(" 123")]
    [InlineData("１２３４")] // 全形數字
    [InlineData("")]
    [InlineData(null)]
    public async Task 不是_4_位數字的_PIN_會被拒絕(string? pin)
    {
        var client = _host.NewBrowser();
        var name = UniqueName();

        var response = await AddMemberRawAsync(client, name, pin);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiError>(Ct);
        Assert.Equal("invalid-pin", error!.Code);
        var members = await client.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct);
        Assert.DoesNotContain(members!, m => m.Name == name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("一二三四五六七八九十一二三四五六七八九十一")]
    public async Task 名稱空白或太長會被拒絕(string? name)
    {
        var response = await AddMemberRawAsync(_host.NewBrowser(), name, "1234");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid-name", (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
    }

    [Fact]
    public async Task 名稱不可重複_不分大小寫()
    {
        var client = _host.NewBrowser();
        var name = UniqueName("Amy");
        await CreateMemberAsync(client, name);

        var response = await AddMemberRawAsync(client, name.ToUpperInvariant(), "5678");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("name-taken", (await response.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);
    }

    [Fact]
    public async Task 資料庫中只有_PIN_雜湊_沒有明碼()
    {
        var client = _host.NewBrowser();
        const string pin = "7391";
        var member = await CreateMemberAsync(client, pin: pin);

        // 掃過 Members 資料表每一個欄位的值：沒有任何一格等於明碼 PIN
        var rows = _host.Query("SELECT Name, PinHash, SecurityStamp FROM Members WHERE Id = " + member.Id,
            r => (Name: r.GetString(0), Hash: r.GetString(1), Stamp: r.GetString(2)));
        var row = Assert.Single(rows);
        Assert.DoesNotContain(pin, new[] { row.Name, row.Hash, row.Stamp });

        // 存進去的是 ASP.NET Core Identity 的加鹽雜湊：能驗證出正確 PIN、驗證不過錯的 PIN
        var hasher = new PasswordHasher<Member>();
        var probe = new Member { Name = row.Name, PinHash = row.Hash, SecurityStamp = row.Stamp };
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(probe, row.Hash, pin));
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(probe, row.Hash, "7392"));

        // 加鹽：兩位 PIN 相同的成員，雜湊不會相同
        var other = await CreateMemberAsync(client, pin: pin);
        var hashes = _host.Query("SELECT PinHash FROM Members WHERE Id IN (" + member.Id + "," + other.Id + ")", r => r.GetString(0));
        Assert.Equal(2, hashes.Distinct().Count());
    }

    [Fact]
    public async Task 可以改名_不能改成別人的名稱或空白()
    {
        var (browser, me) = await _host.SignedInAsync();
        var taken = UniqueName("別人");
        await CreateMemberAsync(_host.NewBrowser(), taken);
        var newName = UniqueName("新名");

        var ok = await browser.PutAsJsonAsync("/api/me", new RenameRequest(newName), Ct);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(me with { Name = newName }, await ok.Content.ReadFromJsonAsync<MemberDto>(Ct));
        Assert.Equal(newName, (await browser.GetFromJsonAsync<MemberDto>("/api/me", Ct))!.Name);

        var duplicate = await browser.PutAsJsonAsync("/api/me", new RenameRequest(taken), Ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var blank = await browser.PutAsJsonAsync("/api/me", new RenameRequest("  "), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);

        // 改回自己現在的名稱（只是換大小寫）不算重複
        var recase = await browser.PutAsJsonAsync("/api/me", new RenameRequest(newName.ToUpperInvariant()), Ct);
        Assert.Equal(HttpStatusCode.OK, recase.StatusCode);
    }

    [Fact]
    public async Task 修改_PIN_需要舊_PIN_舊的錯誤就拒絕()
    {
        var (browser, me) = await _host.SignedInAsync(pin: "1111");

        var wrongOld = await browser.PostAsJsonAsync("/api/me/pin", new ChangePinRequest("9999", "2222"), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, wrongOld.StatusCode);
        Assert.Equal("pin-incorrect", (await wrongOld.Content.ReadFromJsonAsync<ApiError>(Ct))!.Code);

        var badNew = await browser.PostAsJsonAsync("/api/me/pin", new ChangePinRequest("1111", "22"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badNew.StatusCode);

        // 舊 PIN 錯誤時沒有任何變動：舊 PIN 仍可進入
        var stillOld = await SignInAsync(_host.NewBrowser(), me.Id, "1111");
        Assert.Equal(HttpStatusCode.OK, stillOld.StatusCode);

        var changed = await browser.PostAsJsonAsync("/api/me/pin", new ChangePinRequest("1111", "2222"), Ct);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        // 之後只有新 PIN 能進入
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(_host.NewBrowser(), me.Id, "1111")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(_host.NewBrowser(), me.Id, "2222")).StatusCode);
        // 目前這台改完 PIN 後仍維持登入
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task 修改_PIN_後其他裝置上的舊登入失效()
    {
        var (phone, me) = await _host.SignedInAsync(pin: "1111");
        var tablet = _host.NewBrowser();
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(tablet, me.Id, "1111")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tablet.GetAsync("/api/me", Ct)).StatusCode);

        await phone.PostAsJsonAsync("/api/me/pin", new ChangePinRequest("1111", "2222"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, (await tablet.GetAsync("/api/me", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task 刪除成員需要_PIN_成功後成員與個人資料都消失()
    {
        var (browser, me) = await _host.SignedInAsync(pin: "4321");
        await browser.PutAsJsonAsync("/api/me/settings/theme", new SettingValueRequest("dark"), Ct);
        Assert.Single(_host.Query("SELECT 1 FROM MemberSettings WHERE MemberId = " + me.Id, r => r.GetInt32(0)));

        var wrong = await DeleteMeAsync(browser, "0000");
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/me", Ct)).StatusCode);

        var deleted = await DeleteMeAsync(browser, "4321");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var members = await browser.GetFromJsonAsync<List<MemberDto>>("/api/members", Ct);
        Assert.DoesNotContain(members!, m => m.Id == me.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/me", Ct)).StatusCode);
        Assert.Empty(_host.Query("SELECT 1 FROM MemberSettings WHERE MemberId = " + me.Id, r => r.GetInt32(0)));
        Assert.Equal(HttpStatusCode.NotFound, (await SignInAsync(_host.NewBrowser(), me.Id, "4321")).StatusCode);
    }

    [Fact]
    public async Task 成員被刪除後其他裝置上的登入也失效()
    {
        var (phone, me) = await _host.SignedInAsync(pin: "4321");
        var tablet = _host.NewBrowser();
        await SignInAsync(tablet, me.Id, "4321");

        await DeleteMeAsync(phone, "4321");

        Assert.Equal(HttpStatusCode.Unauthorized, (await tablet.GetAsync("/api/me", Ct)).StatusCode);
    }

    private static Task<HttpResponseMessage> DeleteMeAsync(HttpClient client, string pin) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/me") { Content = JsonContent.Create(new ConfirmPinRequest(pin)) }, Ct);
}
