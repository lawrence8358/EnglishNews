using EnglishNews.Core.Admins;
using EnglishNews.Core.Exercises;
using EnglishNews.Core.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace EnglishNews.Core.Data;

public sealed class EnglishNewsDbContext(DbContextOptions<EnglishNewsDbContext> options) : DbContext(options)
{
    public DbSet<LessonAudioTiming> LessonAudioTimings => Set<LessonAudioTiming>();
    public DbSet<AlignerToken> AlignerTokens => Set<AlignerToken>();
    public DbSet<LearningReview> LearningReviews => Set<LearningReview>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<Admin> Admins => Set<Admin>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<MemberSetting> MemberSettings => Set<MemberSetting>();
    public DbSet<Lesson> Lessons => Set<Lesson>();
    public DbSet<LessonLevel> LessonLevels => Set<LessonLevel>();
    public DbSet<LessonVocabulary> LessonVocabulary => Set<LessonVocabulary>();
    public DbSet<LessonAudio> LessonAudios => Set<LessonAudio>();
    public DbSet<RawPage> RawPages => Set<RawPage>();
    public DbSet<SyncRun> SyncRuns => Set<SyncRun>();
    public DbSet<LessonFavorite> LessonFavorites => Set<LessonFavorite>();
    public DbSet<LessonReadingPosition> LessonReadingPositions => Set<LessonReadingPosition>();
    public DbSet<Flashcard> Flashcards => Set<Flashcard>();
    public DbSet<Exercise> Exercises => Set<Exercise>();
    public DbSet<ExerciseQuestion> ExerciseQuestions => Set<ExerciseQuestion>();
    public DbSet<ExerciseAttempt> ExerciseAttempts => Set<ExerciseAttempt>();
    public DbSet<ExerciseMistake> ExerciseMistakes => Set<ExerciseMistake>();
    public DbSet<LessonWriting> LessonWritings => Set<LessonWriting>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite 不保存 DateTime 的 Kind：一律以 UTC 寫入，讀回時標成 UTC，API 輸出才會帶時區
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AlignerToken>().HasIndex(x => x.Hash).IsUnique();
        modelBuilder.Entity<LessonAudioTiming>(e =>
        {
            e.HasIndex(x => new { x.LessonId, x.Level, x.Voice }).IsUnique();
            e.HasOne<Lesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LessonReadingPosition>(e =>
        {
            e.HasKey(x => new { x.MemberId, x.LessonId });
            e.HasIndex(x => new { x.MemberId, x.UpdatedAt });
            e.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Lesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LearningReview>(e =>
        {
            e.HasIndex(x => new { x.MemberId, x.ReviewedAt });
            e.Property(x => x.Source).HasMaxLength(20);
            e.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LessonWriting>(e =>
        {
            e.HasKey(x => new { x.MemberId, x.LessonId });
            e.Property(x => x.Note).HasMaxLength(10000);
            e.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Lesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LessonFavorite>(e =>
        {
            e.HasKey(x => new { x.MemberId, x.LessonId });
            e.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Lesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ExerciseAttempt>(e =>
        {
            e.HasIndex(x => new { x.MemberId, x.ExerciseId, x.SubmittedAt });
            e.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Exercise>().WithMany().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ExerciseMistake>(e =>
        {
            e.HasKey(x => new { x.MemberId, x.QuestionId });
            e.Property(x => x.LastResponse).HasMaxLength(ExerciseRules.ResponseMaxLength);
            e.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Question).WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Flashcard>(e =>
        {
            // 同一位成員在同一課同一個字只有一張卡（單字不分大小寫），重複加入由唯一索引保證
            e.Property(x => x.Word).HasMaxLength(200).UseCollation("NOCASE");
            e.Property(x => x.Definition).HasMaxLength(1000);
            e.Property(x => x.Example).HasMaxLength(2000);
            e.HasIndex(x => new { x.MemberId, x.LessonId, x.Word }).IsUnique();
            // 複習時依成員找「到期的卡」
            e.HasIndex(x => new { x.MemberId, x.DueAt });
            e.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Lesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AppSetting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
        });

        modelBuilder.Entity<Admin>(e =>
        {
            // 主鍵固定為 1，資料庫層級保證最多一位管理員
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Username).HasMaxLength(AdminRules.UsernameMaxLength).UseCollation("NOCASE");
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.Property(x => x.SecurityStamp).HasMaxLength(50);
        });

        modelBuilder.Entity<Member>(e =>
        {
            // 名稱不分大小寫、不可重複
            e.Property(x => x.Name).HasMaxLength(MemberRules.NameMaxLength).UseCollation("NOCASE");
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.PinHash).HasMaxLength(200);
            e.Property(x => x.SecurityStamp).HasMaxLength(50);
        });

        // 個人資料表的模式：複合主鍵含 MemberId、外鍵 cascade，刪除成員時個人資料一併刪除
        modelBuilder.Entity<MemberSetting>(e =>
        {
            e.HasKey(x => new { x.MemberId, x.Key });
            e.Property(x => x.Key).HasMaxLength(MemberRules.SettingKeyMaxLength);
            e.Property(x => x.Value).HasMaxLength(MemberRules.SettingValueMaxLength);
            e.HasOne(x => x.Member).WithMany(x => x.Settings).HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Lesson>(e =>
        {
            e.HasIndex(x => new { x.Date, x.Slug }).IsUnique();
            e.Property(x => x.Slug).HasMaxLength(200);
            e.Property(x => x.Title).HasMaxLength(500);
            e.Property(x => x.SourcePath).HasMaxLength(300);
            e.Property(x => x.ImageSourcePath).HasMaxLength(300);
            e.Property(x => x.Difficulty).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ContentStatus).HasConversion<string>().HasMaxLength(20).HasDefaultValue(LessonContentStatus.Pending);
            e.Property(x => x.ContentError).HasMaxLength(1000);
            e.Property(x => x.ImageLocalPath).HasMaxLength(400);
            e.Property(x => x.MediaStatus).HasConversion<string>().HasMaxLength(20).HasDefaultValue(LessonMediaStatus.Pending);
            e.Property(x => x.MediaError).HasMaxLength(1000);
            e.HasMany(x => x.Levels).WithOne().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Audios).WithOne().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.VocabularyStatus).HasConversion<string>().HasMaxLength(20).HasDefaultValue(VocabularyStatus.Pending);
            e.Property(x => x.VocabularyError).HasMaxLength(1000);
            e.HasMany(x => x.Vocabulary).WithOne().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.ExerciseStatus).HasConversion<string>().HasMaxLength(20).HasDefaultValue(ExerciseStatus.Pending);
            e.Property(x => x.ExerciseError).HasMaxLength(1000);
            e.HasMany(x => x.Exercises).WithOne().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Exercise>(e =>
        {
            e.HasIndex(x => new { x.LessonId, x.Kind }).IsUnique();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.SourcePath).HasMaxLength(300);
            e.Property(x => x.AnswerProblem).HasMaxLength(1000);
            e.HasMany(x => x.Questions).WithOne().HasForeignKey(x => x.ExerciseId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExerciseQuestion>(e =>
        {
            e.HasIndex(x => new { x.ExerciseId, x.Position }).IsUnique();
        });

        modelBuilder.Entity<LessonAudio>(e =>
        {
            e.HasIndex(x => new { x.LessonId, x.Level, x.Kind }).IsUnique();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.LocalPath).HasMaxLength(400);
        });

        modelBuilder.Entity<LessonVocabulary>(e =>
        {
            e.HasIndex(x => new { x.LessonId, x.Position }).IsUnique();
        });

        modelBuilder.Entity<LessonLevel>(e =>
        {
            e.HasIndex(x => new { x.LessonId, x.Level }).IsUnique();
        });

        modelBuilder.Entity<RawPage>(e =>
        {
            e.HasIndex(x => x.SourcePath).IsUnique();
            e.Property(x => x.SourcePath).HasMaxLength(300);
            e.Property(x => x.LocalPath).HasMaxLength(400);
        });

        modelBuilder.Entity<SyncRun>(e =>
        {
            e.Property(x => x.Trigger).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.TargetMonth).HasMaxLength(7);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.HasMany(x => x.Failures).WithOne().HasForeignKey(x => x.SyncRunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SyncFailure>(e =>
        {
            e.Property(x => x.Item).HasMaxLength(500);
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
