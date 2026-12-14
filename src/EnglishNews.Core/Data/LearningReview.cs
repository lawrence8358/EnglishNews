namespace EnglishNews.Core.Data;

/// <summary>每次完成作答或複習的統計快照；時間一律為 UTC，依成員保存。</summary>
public sealed class LearningReview
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public DateTime ReviewedAt { get; set; }
    public required string Source { get; set; }
    public int CorrectCount { get; set; }
    public int QuestionCount { get; set; }
}
