using EnglishNews.Core.Admins;
using EnglishNews.Core.Data;
using EnglishNews.Core.Exercises;
using EnglishNews.Core.Http;
using EnglishNews.Core.Lessons;
using EnglishNews.Core.Media;
using EnglishNews.Core.Members;
using Microsoft.AspNetCore.Identity;
using EnglishNews.Core.Source;
using EnglishNews.Core.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace EnglishNews.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>註冊站台設定、SQLite 資料庫、連原站的 HttpClient、來源抓取與同步服務。</summary>
    public static IServiceCollection AddEnglishNewsCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EnglishNewsOptions>()
            .Bind(configuration.GetSection(EnglishNewsOptions.SectionName))
            .PostConfigure<IHostEnvironment>((options, env) =>
            {
                // 相對路徑以內容根目錄為基準，避免依賴啟動時的工作目錄
                options.DataRoot = Path.GetFullPath(
                    string.IsNullOrWhiteSpace(options.DataRoot) ? EnglishNewsOptions.DefaultDataRoot : options.DataRoot,
                    env.ContentRootPath);
            });

        // 成員 PIN 的雜湊與防亂試
        services.AddOptions<PinThrottleOptions>().Bind(configuration.GetSection($"{EnglishNewsOptions.SectionName}:PinThrottle"));
        services.AddSingleton<IPasswordHasher<Member>, PasswordHasher<Member>>();
        services.AddSingleton<IPinDelay, RealPinDelay>();
        services.AddSingleton<PinGuard>();
        services.AddSingleton<IPasswordHasher<Admin>, PasswordHasher<Admin>>();
        services.AddSingleton<AdminPasswordGuard>();

        services.AddDbContext<EnglishNewsDbContext>((sp, builder) =>
        {
            var options = sp.GetRequiredService<IOptions<EnglishNewsOptions>>().Value;
            builder.UseSqlite(new SqliteConnectionStringBuilder { DataSource = options.DatabasePath }.ToString());
        });

        services.AddHttpClient(OriginHttpClient.Name, (sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<EnglishNewsOptions>>().Value;
            client.BaseAddress = new Uri(options.OriginBaseUrl);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("EnglishNewsHome/1.0 (family-learning; contact: owner)");
            client.Timeout = TimeSpan.FromSeconds(60);
        });

        services.AddOptions<FetchOptions>().Bind(configuration.GetSection(FetchOptions.SectionName));
        services.AddOptions<SyncOptions>().Bind(configuration.GetSection(SyncOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<OriginThrottle>();
        services.AddScoped<SourceFetcher>();
        services.AddScoped<LessonContentLoader>();
        services.AddScoped<VocabularyLoader>();
        services.AddScoped<ExerciseLoader>();
        services.AddScoped<ILearningActivityRecorder, LearningActivityRecorder>();
        services.AddScoped<LessonMediaLoader>();
        services.AddScoped<SyncRunner>();
        services.AddScoped<SyncScheduleStore>();
        services.AddSingleton<SyncCoordinator>();

        return services;
    }

    /// <summary>
    /// 啟動時的初始化：建立資料庫與媒體資料夾，並自動套用尚未執行的 EF Core migration。
    /// </summary>
    public static async Task InitializeEnglishNewsAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<EnglishNewsOptions>>().Value;

        Directory.CreateDirectory(Path.GetDirectoryName(options.DatabasePath)!);
        Directory.CreateDirectory(options.MediaPath);
        Directory.CreateDirectory(Path.Combine(options.MediaPath, "raw"));
        Directory.CreateDirectory(Path.Combine(options.MediaPath, "audio"));
        Directory.CreateDirectory(Path.Combine(options.MediaPath, "images"));
        Directory.CreateDirectory(options.KeysPath);
        scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("EnglishNews.Storage")
            .LogInformation("資料根目錄：{DataRoot}", options.DataRoot);

        var db = scope.ServiceProvider.GetRequiredService<EnglishNewsDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
        // WAL 讓排程寫入與網頁讀取不互相阻塞
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);

        await SyncCoordinator.MarkInterruptedRunsAsync(db, scope.ServiceProvider.GetRequiredService<TimeProvider>(), cancellationToken);
    }
}
