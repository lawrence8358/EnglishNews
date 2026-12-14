using EnglishNews.Core.Data;

namespace EnglishNews.Core;

public interface ILearningActivityRecorder
{
    Task RecordAsync(int memberId, string source, int correct, int total, CancellationToken ct = default);
}

/// <summary>與呼叫端共用 DbContext；作答流程可用交易將作答與統計一起提交。</summary>
public sealed class LearningActivityRecorder(EnglishNewsDbContext db, TimeProvider time) : ILearningActivityRecorder
{
    public async Task RecordAsync(int memberId, string source, int correct, int total, CancellationToken ct = default)
    {
        if (source is not ("exercise" or "flashcard" or "mistakes")) throw new ArgumentException("未知的學習來源。", nameof(source));
        if (total < 0 || correct < 0 || correct > total) throw new ArgumentOutOfRangeException(nameof(correct));
        db.LearningReviews.Add(new LearningReview
        {
            MemberId = memberId, Source = source, ReviewedAt = time.GetUtcNow().UtcDateTime,
            CorrectCount = correct, QuestionCount = total,
        });
        await db.SaveChangesAsync(ct);
    }
}
