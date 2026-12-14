namespace EnglishNews.Core.Data;

/// <summary>每位成員的收藏。</summary>
public sealed class LessonFavorite
{
    public int MemberId { get; set; }
    public int LessonId { get; set; }
}

/// <summary>
/// 課程進度依練習完成度計算：這一課可以對答案的練習（<see cref="Exercise.HasAnswers"/>）中，
/// 成員至少交過一次作答的比例。沒有可對答案的練習時進度為 0。
/// </summary>
public static class LessonProgress
{
    public static int Percent(int completed, int total) => total == 0 ? 0 : (int)Math.Round(100d * completed / total);
}
