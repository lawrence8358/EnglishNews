namespace EnglishNews.Core.Data;

/// <summary>成員最後閱讀的難度與段落；段落從 1 開始，與練習完成度分開保存。</summary>
public sealed class LessonReadingPosition
{
    public int MemberId { get; set; }
    public int LessonId { get; set; }
    public int Level { get; set; }
    public int Paragraph { get; set; }
    public DateTime UpdatedAt { get; set; }
}
