namespace EnglishNews.Core.Data;

/// <summary>
/// 成員的單字卡：在某一課把課程單字表中的字加入自己的單字卡。個人資料，以成員為鍵（刪除成員時一併刪除）。
/// 卡片內容是加入當下單字表的快照（單字、意思、本課例句），課程之後重新解析也不會讓卡片消失或改變；
/// 同一位成員在同一課加入同一個字只會有一張卡（不分大小寫）。
/// 複習排程（間隔重複）的狀態也存在這張卡上，演算法見 <see cref="Reviewing.FlashcardScheduler"/>。
/// </summary>
public sealed class Flashcard
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public int LessonId { get; set; }
    public required string Word { get; set; }

    /// <summary>原站提供的英文解釋；單字表沒有解釋時為 null。</summary>
    public string? Definition { get; set; }

    /// <summary>本課課文中的例句；找不到時為 null。</summary>
    public string? Example { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>下次複習的時間（UTC）。新加入的卡片馬上到期。</summary>
    public DateTime DueAt { get; set; }

    /// <summary>目前的複習間隔（天）；0 表示還沒有記得過，或剛忘記、今天要再複習。</summary>
    public int IntervalDays { get; set; }

    /// <summary>連續「記得」的次數；「不記得」會歸零。</summary>
    public int Repetitions { get; set; }

    /// <summary>簡易難度係數（SM-2 的 ease factor）：越大間隔成長越快，越常忘記越小。</summary>
    public double EaseFactor { get; set; } = Reviewing.FlashcardScheduler.InitialEase;

    /// <summary>累計「不記得」的次數。</summary>
    public int Lapses { get; set; }

    /// <summary>最近一次複習的時間；還沒複習過為 null。</summary>
    public DateTime? LastReviewedAt { get; set; }
}
