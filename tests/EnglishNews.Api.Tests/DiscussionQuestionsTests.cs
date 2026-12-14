using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Core.Parsing;
using EnglishNews.Web.Api;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

public sealed class DiscussionQuestionsTests
{
    private static readonly string[] Answers =
    [
        "Which seed would you plant if you lived on a cloud?",
        "How could a beetle carry a watering can?",
        "Where should Mira put the glass ladder?",
        "What tune would suit a brass flute?",
        "Why might a dragon enjoy gardening?",
        "Who would feed the paper fish?",
        "When should the moonflowers open?",
        "Would you invite a frog to lunch?",
        "How many pumpkins could a balloon lift?",
        "What could oak birds discuss?",
        "Which colour would you paint the greenhouse?",
        "Could a blanket help a seed sleep?",
        "What would you grow beside the pond?",
        "How would you reach a rooftop roof?",
        "Where could the keeper store the soup?",
        "Would a rainbow make a useful bridge?",
        "What might the next experiment find?",
        "Who could lead the rooftop parade?",
        "How would you keep the ladder steady?",
        "Which guest would you ask to return?",
    ];

    private static string Sample(string slug) => File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "Fixtures", "source-site", "2612", slug + "-q.html"));

    [Fact]
    public void 虛構樣本解析出全部二十題亂序字詞與答案()
    {
        var parsed = DiscussionQuestionsParser.Parse(Sample("261210-cloudberry-garden"));
        Assert.Equal(20, parsed.Gaps.Count);
        Assert.Equal(Answers, parsed.Gaps.Select(g => Assert.Single(g.Answers)));
        Assert.Equal("? cloud a on lived you if plant you would seed Which", parsed.Gaps[0].Before);
        Assert.Equal("? return to ask you would guest Which", parsed.Gaps[19].Before);
        foreach (var gap in parsed.Gaps)
        {
            // 每題字詞須與標準答案完全同一組，包含重複字詞與問號。
            var expected = Answers[gap.Position].Replace("?", " ?").Split(' ').Order().ToArray();
            Assert.Equal(expected, gap.Before.Split(' ').Order().ToArray());
            Assert.Null(gap.Hint);
        }
        Assert.Empty(parsed.WordBank);
        Assert.Empty(parsed.Ending);
    }

    [Fact]
    public void Harder_樣本同樣解析二十題_缺答案保留題目_題數異常回報錯誤()
    {
        var html = Sample("261207-clockwork-fox");
        var parsed = DiscussionQuestionsParser.Parse(html);
        Assert.Equal(20, parsed.Gaps.Count);
        Assert.All(parsed.Gaps, g => Assert.Single(g.Answers));
        var noAnswers = System.Text.RegularExpressions.Regex.Replace(html, @"I\[\d+\]\[1\]\[\d+\]\[0\]\s*=.*?;", "");
        Assert.All(DiscussionQuestionsParser.Parse(noAnswers).Gaps, g => Assert.Empty(g.Answers));
        Assert.Throws<HotPotatoesParseException>(() => DiscussionQuestionsParser.Parse(
            "<div class='ClozeBody'>words<span id='GapSpan0'></span></div>"));
    }

    [Fact]
    public async Task 管理員同步後提交重組問句_沿用批改與成員錯題隔離_重解析保留紀錄()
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
        var url = $"/api/lessons/{lesson.Id}/exercises";
        Assert.DoesNotContain("\"answers\"", await a.GetStringAsync(url, Ct));
        var exercise = (await a.GetFromJsonAsync<LessonExercisesResponse>(url, Ct))!.Exercises.Single(e => e.Kind == "discussion-questions");
        Assert.Equal(20, exercise.Questions.Count);
        Assert.True(exercise.HasAnswers);
        var responses = Answers.Select(s => s.Replace("?", " ?")).ToArray();
        responses[0] = "wrong order";
        var response = await a.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts", new SubmitAttemptRequest(responses), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<AttemptResponse>(Ct))!;
        Assert.Equal(19, result.CorrectCount);
        Assert.Equal(Answers[0], Assert.Single(result.Results[0].Answers));
        Assert.False(result.Results[0].Correct);
        var mistake = Assert.Single((await a.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!);
        Assert.Equal("discussion-questions", mistake.Kind);
        Assert.Empty((await b.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!);
        Assert.Empty((await b.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{lesson.Id}/exercises", Ct))!.Attempts);
        Assert.Equal(HttpStatusCode.OK, (await b.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts", new SubmitAttemptRequest(Answers), Ct)).StatusCode);
        Assert.Empty((await b.GetFromJsonAsync<List<MistakeResponse>>("/api/me/mistakes", Ct))!);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/lessons/{lesson.Id}/reparse", null, Ct)).StatusCode);
        var latest = Assert.Single((await a.GetFromJsonAsync<LessonAttemptsResponse>($"/api/me/lessons/{lesson.Id}/exercises", Ct))!.Attempts);
        Assert.Equal(exercise.Id, latest.ExerciseId);
        Assert.Equal(19, latest.CorrectCount);
        Assert.Equal(1, factory.Origin.CountRequests("2612/261210-cloudberry-garden-q.html"));
    }
}
