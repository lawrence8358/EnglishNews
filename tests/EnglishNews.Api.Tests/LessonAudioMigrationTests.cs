using EnglishNews.Core.Data;
using EnglishNews.Core.Exercises;
using EnglishNews.Core.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EnglishNews.Api.Tests;

/// <summary>
/// 音檔依難度保存的 migration：已經同步過的課程升級後，既有的音檔要標成主課程頁（Level 3／6）的，
/// 媒體狀態改回待下載，下次同步才會補抓其他難度的音檔，不必人工重設。
/// </summary>
public sealed class LessonAudioMigrationTests : IDisposable
{
    private const string Before = "20261213133652_Phase3Features";
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), "englishnews-tests", $"{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    private EnglishNewsDbContext NewContext()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);
        return new EnglishNewsDbContext(new DbContextOptionsBuilder<EnglishNewsDbContext>().UseSqlite($"Data Source={_dbPath}").Options);
    }

    [Fact]
    public async Task 升級後既有音檔標成主課程頁的難度_媒體狀態改回待下載()
    {
        await using var db = NewContext();
        await db.GetService<IMigrator>().MigrateAsync(Before, Ct);

        // 升級前的資料：一課 Easier、一課 Harder，媒體都已「就緒」，各有一個主課程頁的音檔
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Lessons" ("Id","Date","Slug","Title","Summary","Difficulty","SourcePath","CreatedAt","ContentStatus","MediaStatus","VocabularyStatus","ExerciseStatus")
            VALUES (1,'2026-12-10','easier-one','T','S','Easier','2612/a.html','2026-12-10','Ready','Ready','Ready','Ready'),
                   (2,'2026-12-07','harder-one','T','S','Harder','2612/b.html','2026-12-07','Ready','Ready','Ready','Ready');
            INSERT INTO "LessonAudios" ("LessonId","Kind","LocalPath","SizeBytes")
            VALUES (1,'MediumAmerican','audio/2612/a-a.mp3',10), (1,'MediumBritish','audio/2612/a.mp3',10), (2,'Fastest','audio/2612/b-ff.mp3',10);
            """, Ct);

        await db.Database.MigrateAsync(Ct);

        var audios = await db.LessonAudios.AsNoTracking().OrderBy(a => a.LessonId).ThenBy(a => a.Kind).ToListAsync(Ct);
        Assert.Equal([3, 3, 6], audios.Select(a => a.Level));
        Assert.All(await db.Lessons.AsNoTracking().ToListAsync(Ct), l => Assert.Equal(LessonMediaStatus.Pending, l.MediaStatus));
        // 其他狀態不動
        Assert.All(await db.Lessons.AsNoTracking().ToListAsync(Ct), l => Assert.Equal(ExerciseStatus.Ready, l.ExerciseStatus));
        // 同一課的同一種音檔現在可以有不同難度各一個
        db.LessonAudios.Add(new LessonAudio { LessonId = 1, Level = 0, Kind = AudioKind.Fastest, LocalPath = "audio/2612/a-0ff.mp3" });
        db.LessonAudios.Add(new LessonAudio { LessonId = 1, Level = 1, Kind = AudioKind.Fastest, LocalPath = "audio/2612/a-1ff.mp3" });
        await db.SaveChangesAsync(Ct);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
}
