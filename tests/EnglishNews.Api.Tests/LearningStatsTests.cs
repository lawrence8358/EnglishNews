using System.Net;
using System.Net.Http.Json;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Core;
using EnglishNews.Core.Data;
using EnglishNews.Web.Api;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

public sealed class LearningStatsTests
{
    [Fact]
    public async Task 部分無答案不計分母且升級回填舊作答不重複()
    {
        using var factory = new TestApiFactory
        {
            Origin = new FakeOriginHandler([Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site")])
                .Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
        };
        const string path = "2612/261210-cloudberry-garden-grammar.html";
        var html = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site", path), Ct);
        // 沿用虛構樣本，只保留第一題答案，模擬部分答案解析不到。
        html = System.Text.RegularExpressions.Regex.Replace(html, @"I\[(?!0\])\d+\]\[1\]\[0\]\[0\] = '[^']*';", m => m.Value[..m.Value.IndexOf('=')] + "= '';" );
        factory.Origin.Override(path, html);
        using var client = factory.CreateClient();
        var member = await MemberTestHost.CreateMemberAsync(client);
        await MemberTestHost.SignInAsync(client, member.Id, "1234");
        using var admin = await factory.CreateAdminClientAsync();
        await RunAsync(admin);
        var lesson = (await LessonsAsync(client)).Single(l => l.Slug == "cloudberry-garden");
        var exercise = (await client.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lesson.Id}/exercises", Ct))!.Exercises.Single(e => e.Kind == "verb-tense");
        var answers = Enumerable.Repeat<string?>("", exercise.Questions.Count).ToArray();
        answers[0] = "called";
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts", new SubmitAttemptRequest(answers), Ct)).StatusCode);
        Assert.Equal(100, (await client.GetFromJsonAsync<LearningStatsResponse>("/api/me/stats", Ct))!.OverallAccuracy);
        // 降回前一版再升級，模擬舊安裝已有作答；只透過 API 確認回填後的結果。
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
            var previous = db.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_AddLearningReviews", StringComparison.Ordinal)).Last();
            await db.GetService<IMigrator>().MigrateAsync(previous, Ct);
            await db.Database.MigrateAsync(Ct);
            await db.Database.MigrateAsync(Ct);
        }
        var stats = (await client.GetFromJsonAsync<LearningStatsResponse>("/api/me/stats", Ct))!;
        Assert.Equal(100, stats.OverallAccuracy);
        Assert.Equal(1, stats.StreakDays);
        Assert.Equal(84, stats.Calendar!.Count);
        Assert.Equal(stats.Today, stats.Calendar.Last().Date);
        Assert.Equal(stats.Today.AddDays(-83), stats.Calendar[0].Date);
        Assert.Equal(1, stats.WeeklyActiveMinutes);
        Assert.Single(stats.Practices!);
        Assert.Equal("verb-tense", stats.Practices![0].Kind);
        Assert.Equal(100, stats.Practices[0].Accuracy);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.Parse("2026-12-13T16:10:00Z");
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("測試 UTC+8", TimeSpan.FromHours(8), "測試 UTC+8", "測試 UTC+8");
    }

    [Fact]
    public async Task 固定本機日期驗證連續天數中斷重置加權正確率與成員隔離()
    {
        using var root = new TestApiFactory
        {
            Origin = new FakeOriginHandler([Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site")])
                .Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
        };
        var clock = new Clock();
        using var factory = root.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
            // 統計可回到固定日期；登入 cookie 使用真實時鐘，避免 HttpClient 丟棄已過期的測試 cookie。
            s.PostConfigureAll<CookieAuthenticationOptions>(options => options.TimeProvider = TimeProvider.System);
        }));
        using var a = factory.CreateClient();
        using var b = factory.CreateClient();
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me/stats", Ct)).StatusCode);
        var memberA = await MemberTestHost.CreateMemberAsync(a);
        var memberB = await MemberTestHost.CreateMemberAsync(b);
        await MemberTestHost.SignInAsync(a, memberA.Id, "1234");
        await MemberTestHost.SignInAsync(b, memberB.Id, "1234");
        using var admin = await factory.CreateAdminClientAsync();
        await RunAsync(admin);
        var lesson = (await LessonsAsync(a)).Single(l => l.Slug == "cloudberry-garden");
        var exercises = (await a.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lesson.Id}/exercises", Ct))!.Exercises;
        var exercise = exercises.Single(e => e.Kind == "verb-tense");

        async Task Submit(string at, int correct)
        {
            clock.Now = DateTimeOffset.Parse(at);
            var answers = Enumerable.Repeat("", exercise.Questions.Count).ToArray();
            if (correct > 0) answers[0] = "called";
            if (correct > 1) answers[1] = "covered";
            Assert.Equal(HttpStatusCode.OK, (await a.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts", new SubmitAttemptRequest(answers), Ct)).StatusCode);
        }
        async Task<LearningStatsResponse> Stats(HttpClient client) => (await client.GetFromJsonAsync<LearningStatsResponse>("/api/me/stats", Ct))!;

        Assert.Null((await Stats(a)).OverallAccuracy);
        // 本機 12/7 23:59：在近七天（12/8 起）之外。
        await Submit("2026-12-07T15:59:00Z", 0);
        await Submit("2026-12-11T16:01:00Z", 1); // 本機 12/12
        await Submit("2026-12-12T16:01:00Z", 2); // 本機 12/13
        await Submit("2026-12-13T15:59:00Z", 1); // 同一天不重複計日
        // 未有複習 API 的兩種來源，經共用服務寫入，驗證少題數複習也按題加權。
        clock.Now = DateTimeOffset.Parse("2026-12-13T16:01:00Z");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var recorder = scope.ServiceProvider.GetRequiredService<ILearningActivityRecorder>();
            await recorder.RecordAsync(memberA.Id, "flashcard", 1, 1, Ct);
            await recorder.RecordAsync(memberA.Id, "mistakes", 0, 1, Ct);
        }
        var stats = await Stats(a);
        Assert.Equal(new DateOnly(2026, 12, 14), stats.Today);
        Assert.Equal(3, stats.StreakDays);
        Assert.Equal(Math.Round(500d / 82, 1), stats.OverallAccuracy);
        Assert.Equal(Math.Round(500d / 62, 1), stats.RecentAccuracy);
        Assert.Equal(0, stats.CompletedLessons);
        Assert.Equal(0, (await Stats(b)).StreakDays);
        Assert.Null((await Stats(b)).OverallAccuracy);

        // 今天未學習，昨天的連續紀錄仍保留；多空一天則重置。
        clock.Now = DateTimeOffset.Parse("2026-12-14T16:01:00Z");
        Assert.Equal(3, (await Stats(a)).StreakDays);
        clock.Now = DateTimeOffset.Parse("2026-12-15T16:01:00Z");
        Assert.Equal(0, (await Stats(a)).StreakDays);
        await Submit("2026-12-15T16:02:00Z", 1);
        Assert.Equal(1, (await Stats(a)).StreakDays);

        foreach (var item in exercises.Where(e => e.HasAnswers && e.Id != exercise.Id))
            Assert.Equal(HttpStatusCode.OK, (await a.PostAsJsonAsync($"/api/me/exercises/{item.Id}/attempts", new SubmitAttemptRequest(Enumerable.Repeat<string?>("", item.Questions.Count).ToArray()), Ct)).StatusCode);
        Assert.Equal(1, (await Stats(a)).CompletedLessons);
        Assert.Equal(0, (await Stats(b)).CompletedLessons);
        var response = await a.GetAsync("/api/me/stats", Ct);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }
}
