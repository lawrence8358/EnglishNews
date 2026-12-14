namespace EnglishNews.Core.Data;

/// <summary>每位成員每課的一則筆記與討論回答；題目以穩定的題目 ID 對應。</summary>
public sealed class LessonWriting
{
    public int MemberId { get; set; }
    public int LessonId { get; set; }
    public string Note { get; set; } = string.Empty;
    public string AnswersJson { get; set; } = "{}";
    public DateTime UpdatedAt { get; set; }
}
