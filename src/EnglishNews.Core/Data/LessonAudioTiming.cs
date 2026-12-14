namespace EnglishNews.Core.Data;

/// <summary>家用對齊工具產生的中速時間軸；雜湊確保內容更新後不會沿用舊結果。</summary>
public sealed class LessonAudioTiming
{
    public int Id { get; set; }
    public int LessonId { get; set; }
    public int Level { get; set; }
    public required string Voice { get; set; }
    public int AudioId { get; set; }
    public required string AudioHash { get; set; }
    public required string TextHash { get; set; }
    public required string SentenceStarts { get; set; }
    public string? SentenceEnds { get; set; }
    public double DurationSeconds { get; set; }
    public required string Model { get; set; }
    public int AlgorithmVersion { get; set; }
    public int UnmatchedSentences { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class AlignerToken
{
    public int Id { get; set; }
    public required string Hash { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DisabledAt { get; set; }
    public DateTime? LastSeenAt { get; set; }
}
