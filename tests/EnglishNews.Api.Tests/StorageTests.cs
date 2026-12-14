using System.Net;
using System.Net.Http.Json;
using EnglishNews.Web.Api;
using EnglishNews.Api.Tests.Infrastructure;
using EnglishNews.Api.Tests.Members;
using EnglishNews.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using static EnglishNews.Api.Tests.Infrastructure.SyncApi;

namespace EnglishNews.Api.Tests;

public sealed class StorageTests
{
    [Fact]
    public void 未設定根目錄時使用容器或使用者資料夾_不依賴程式碼位置()
    {
        // 只解析設定，不啟動主機，不在預設位置建立資料。
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = Path.GetTempPath(),
            DisableDefaults = true,
        });
        builder.Services.AddEnglishNewsCore(builder.Configuration);
        using var host = builder.Build();

        var options = host.Services.GetRequiredService<IOptions<EnglishNewsOptions>>().Value;
        var expected = string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath("/data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EnglishNews");
        Assert.Equal(expected, options.DataRoot);
        Assert.True(Path.IsPathFullyQualified(options.DataRoot));
    }

    [Fact]
    public async Task 只設定資料根目錄_啟動與同步的資料都存到該目錄()
    {
        using var factory = new TestApiFactory
        {
            Origin = new FakeOriginHandler([
                Path.Combine(AppContext.BaseDirectory, "Fixtures", "source-site"),
                Path.Combine(AppContext.BaseDirectory, "Samples", "sync-origin"),
            ]).Alias("breakingnewsenglish", "rss/breakingnewsenglish.xml"),
        };
        // 路徑包含空白、中文與分號，確保 SQLite 將整段視為檔名。
        var root = Path.Combine(factory.DataRoot, "自訂 資料;備份");
        factory.Settings["EnglishNews:DataRoot"] = root;
        Assert.False(Directory.Exists(root));

        // 同步只有管理員能觸發；管理員與成員是不同的 cookie，同一個瀏覽器可以兩者並存。
        var client = await factory.CreateAdminClientAsync();
        var run = await RunAsync(client);

        Assert.Equal("Succeeded", run.Status);
        var options = factory.Services.GetRequiredService<IOptions<EnglishNewsOptions>>().Value;
        Assert.Equal(root, options.DataRoot);
        Assert.Equal(Path.Combine(root, "database", "englishnews.db"), options.DatabasePath);
        Assert.Equal(Path.Combine(root, "media"), options.MediaPath);
        Assert.Equal(Path.Combine(root, "keys"), options.KeysPath);
        Assert.True(File.Exists(options.DatabasePath));
        Assert.True(Directory.Exists(options.MediaPath));
        Assert.NotEmpty(Directory.GetFiles(options.KeysPath, "*.xml"));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(options.MediaPath, "raw"), "*.html", SearchOption.AllDirectories));
        Assert.False(File.Exists(factory.DatabasePath));
        Assert.False(Directory.Exists(factory.MediaPath));

        // 課程清單的新增個人資料也必須寫進同一份自訂位置的資料庫。
        var member = await MemberTestHost.CreateMemberAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await MemberTestHost.SignInAsync(client, member.Id, "1234")).StatusCode);
        var lesson = (await LessonsAsync(client))[0];
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync($"/api/me/lessons/{lesson.Id}/favorite", null, Ct)).StatusCode);
        var exercise = (await client.GetFromJsonAsync<LessonExercisesResponse>($"/api/lessons/{lesson.Id}/exercises", Ct))!.Exercises[0];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/me/exercises/{exercise.Id}/attempts",
            new SubmitAttemptRequest([.. exercise.Questions.Select(_ => (string?)"x")]), Ct)).StatusCode);

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = options.DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM LessonFavorites), (SELECT COUNT(*) FROM ExerciseAttempts)";
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(1, reader.GetInt32(0));
        Assert.Equal(1, reader.GetInt32(1));
    }
}
