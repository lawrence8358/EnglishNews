using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Web.Api;
using EnglishNews.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

public sealed class WritingTests
{
    [Fact]
    public async Task 討論回答與筆記可新增修改清空_隔離成員與課程_重解析仍保留()
    {
        using var factory = new TestApiFactory
        {
            Origin = new FakeOriginHandler([
                Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
                Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
            ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
        };
        using var admin = await factory.CreateAdminClientAsync();
        await RunAsync(admin);
        using var a = factory.CreateClient();
        using var b = factory.CreateClient();
        using var guest = factory.CreateClient();
        foreach (var client in new[] { a, b })
        {
            var member = await MemberTestHost.CreateMemberAsync(client);
            await MemberTestHost.SignInAsync(client, member.Id, "1234");
        }
        var lessons = await LessonsAsync(a);
        var lesson = lessons.Single(l => l.Slug == "cloudberry-garden");
        var other = lessons.Single(l => l.Slug == "clockwork-fox");
        var url = $"/api/me/lessons/{lesson.Id}/writing";
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PutAsJsonAsync(url, new SaveWritingRequest("", []), Ct)).StatusCode);
        var empty = (await a.GetFromJsonAsync<WritingResponse>(url, Ct))!;
        Assert.Empty(empty.Note);
        Assert.Empty(empty.Answers);
        Assert.Null(empty.UpdatedAt);
        Assert.Equal(20, empty.Questions.Count);
        var question = empty.Questions[0];
        Assert.Equal("Which seed would you plant if you lived on a cloud?", question.Prompt);
        var request = new SaveWritingRequest("我的課程筆記\n第二行", new() { [question.Id] = "I would plant a cloudberry seed." });
        Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync(url, request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/me/writing", Ct)).StatusCode);
        var overview = (await a.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/me/writing", Ct));
        Assert.Equal(2, overview.GetArrayLength());
        Assert.Equal(lesson.Id, overview[0].GetProperty("lessonId").GetInt32());
        Assert.Equal("課程筆記", overview[0].GetProperty("prompt").GetString());
        Assert.Equal(question.Prompt, overview[1].GetProperty("prompt").GetString());
        Assert.Equal("[]", await b.GetStringAsync("/api/me/writing", Ct));
        var saved = (await a.GetFromJsonAsync<WritingResponse>(url, Ct))!;
        Assert.Equal(request.Note, saved.Note);
        Assert.Equal(request.Answers![question.Id], saved.Answers[question.Id]);
        Assert.NotNull(saved.UpdatedAt);
        Assert.Empty((await b.GetFromJsonAsync<WritingResponse>(url, Ct))!.Answers);
        Assert.Empty((await b.GetFromJsonAsync<WritingResponse>(url, Ct))!.Note);
        Assert.Empty((await a.GetFromJsonAsync<WritingResponse>($"/api/me/lessons/{other.Id}/writing", Ct))!.Note);
        var edited = new SaveWritingRequest("修改後的筆記", new() { [question.Id] = "I would plant two seeds." });
        Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync(url, edited, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b.PutAsJsonAsync(url, new SaveWritingRequest("另一位成員的筆記", []), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/lessons/{lesson.Id}/reparse", null, Ct)).StatusCode);
        saved = (await a.GetFromJsonAsync<WritingResponse>(url, Ct))!;
        Assert.Equal(edited.Note, saved.Note);
        Assert.Equal(edited.Answers![question.Id], saved.Answers[question.Id]);
        Assert.Equal("另一位成員的筆記", (await b.GetFromJsonAsync<WritingResponse>(url, Ct))!.Note);
        Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync(url, new SaveWritingRequest("", []), Ct)).StatusCode);
        Assert.Empty((await a.GetFromJsonAsync<WritingResponse>(url, Ct))!.Answers);
        Assert.Empty((await a.GetFromJsonAsync<WritingResponse>(url, Ct))!.Note);
        Assert.Equal("[]", await a.GetStringAsync("/api/me/writing", Ct));

        var otherQuestion = (await a.GetFromJsonAsync<WritingResponse>($"/api/me/lessons/{other.Id}/writing", Ct))!.Questions[0].Id;
        foreach (var invalid in new SaveWritingRequest[] {
            new(null, []), new("", null), new(new string('x', 10001), []),
            new("", new() { [question.Id] = new string('x', 10001) }),
            new("", new() { [otherQuestion] = "不可跨課" }), new("", new() { [question.Id] = null }),
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync(url, invalid, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync("/api/me/lessons/2147483647/writing", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.PutAsJsonAsync("/api/me/lessons/2147483647/writing", new SaveWritingRequest("", []), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync(url, request, Ct)).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
            await db.ExerciseQuestions.Where(q => q.Id == question.Id).ExecuteDeleteAsync(Ct);
        }
        var afterQuestionRemoved = await a.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/me/writing", Ct);
        Assert.Equal(1, afterQuestionRemoved.GetArrayLength());
        Assert.Equal("課程筆記", afterQuestionRemoved[0].GetProperty("prompt").GetString());
    }
}
