namespace EnglishNews.Core.Data;

/// <summary>主課程頁的單字，依原站順序保存；解釋只使用 PDF 已核對的配對答案。</summary>
public sealed class LessonVocabulary
{
    public int Id { get; set; }
    public int LessonId { get; set; }
    public int Position { get; set; }
    public required string Word { get; set; }
    public string? Definition { get; set; }
    public string? Example { get; set; }
}

public enum VocabularyStatus { Pending, Ready, Missing, Failed }
