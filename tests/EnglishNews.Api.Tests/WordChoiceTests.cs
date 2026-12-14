using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Core.Parsing;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

public sealed class WordChoiceTests
{
    [Theory]
    [InlineData("261210-cloudberry-garden", "word-pairs", 20, "called", "shape")]
    [InlineData("261210-cloudberry-garden", "jc-a", 10, "called", "was")]
    [InlineData("261210-cloudberry-garden", "jc-b", 10, "came", "shape")]
    [InlineData("261207-clockwork-fox", "word-pairs", 20, "uncovered", "viewed")]
    [InlineData("261207-clockwork-fox", "jc-a", 10, "uncovered", "sought")]
    [InlineData("261207-clockwork-fox", "jc-b", 10, "reflects", "viewed")]
    public void 虛構樣本解析選項與答案(string lesson, string suffix, int count, string first, string last)
    {
        var html = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", "2612", $"{lesson}-{suffix}.html"));
        var parsed = suffix == "word-pairs" ? HotPotatoesParser.ParseWordPairs(html) : HotPotatoesParser.ParseParagraphChoice(html);
        Assert.Equal(count, parsed.Gaps.Count);
        Assert.Equal(first, Assert.Single(parsed.Gaps[0].Answers));
        Assert.Equal(last, Assert.Single(parsed.Gaps[^1].Answers));
        Assert.All(parsed.Gaps, g =>
        {
            Assert.Null(g.Hint);
            Assert.Contains(Assert.Single(g.Answers), g.Options);
            if (suffix == "word-pairs") { Assert.Equal(2, g.Options.Count); Assert.DoesNotContain("[", g.Before); }
            else Assert.Equal(parsed.WordBank, g.Options);
        });
        if (suffix != "word-pairs") Assert.Equal(parsed.WordBank.Order(StringComparer.Ordinal), parsed.WordBank);
    }

    [Theory]
    [InlineData("word-pairs", "called", "calls", 20)]
    [InlineData("paragraph-choice-a", "called", "journal", 10)]
    [InlineData("paragraph-choice-b", "came", "singer", 10)]
    public async Task 管理員同步後可作答批改_錯題與最近結果依成員隔離(string kind, string answer, string wrong, int count)
    {
        using var factory = new TestApiFactory
        {
            Origin = new FakeOriginHandler([
                Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
                Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
            ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
        };
        using var admin = await factory.CreateAdminClientAsync();
        Assert.Equal("Succeeded", (await RunAsync(admin)).Status);
        using var a = factory.CreateClient();
        using var b = factory.CreateClient();
        foreach (var client in new[] { a, b })
        {
            var member = await MemberTestHost.CreateMemberAsync(client);
            Assert.Equal(HttpStatusCode.OK, (await MemberTestHost.SignInAsync(client, member.Id, "1234")).StatusCode);
        }
        var lesson = (await LessonsAsync(a)).Single(l => l.Slug == "cloudberry-garden");
        var raw = await a.GetStringAsync($"/api/lessons/{lesson.Id}/exercises", Ct);
        Assert.DoesNotContain("\"answers\"", raw);
        var exercise = (await a.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lesson.Id}/exercises", Ct))!.Exercises.Single(e => e.Kind == kind);
        Assert.Equal(count, exercise.Questions.Count);
        Assert.Contains(answer, exercise.Questions[0].Options);
        var responses = Enumerable.Repeat("", count).ToArray();
        responses[0] = "  " + answer.ToUpperInvariant() + " ";
        var response = await a.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts", new SubmitAttemptRequest(responses), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<AttemptResponse>(Ct))!;
        Assert.Equal(1, result.CorrectCount);
        Assert.Equal(answer, Assert.Single(result.Results[0].Answers));
        Assert.Equal(count - 1, (await a.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!.Count);
        Assert.Empty((await b.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!);
        Assert.Empty((await b.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{lesson.Id}/exercises", Ct))!.Attempts);
        responses[0] = wrong;
        await b.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts", new SubmitAttemptRequest(responses), Ct);
        var latest = Assert.Single((await a.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{lesson.Id}/exercises", Ct))!.Attempts);
        Assert.Equal(1, latest.CorrectCount);
        Assert.Equal(count - 1, (await a.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!.Count);
    }
}
