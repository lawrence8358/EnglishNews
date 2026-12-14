using EnglishNews.Core.Lessons;
using EnglishNews.Core.Media;

namespace EnglishNews.Core.Data;

/// <summary>一則課程（同一則新聞），以日期＋slug 識別。各難度課文、音檔、練習由後續票掛上。</summary>
public sealed class Lesson
{
    public int Id { get; set; }

    /// <summary>課程日期（取自網址的 YYMMDD）。</summary>
    public DateOnly Date { get; set; }

    /// <summary>網址中日期之後的部分，例如 <c>cloudberry-garden</c>。</summary>
    public required string Slug { get; set; }

    public required string Title { get; set; }
    public string Summary { get; set; } = string.Empty;
    public Difficulty Difficulty { get; set; }

    /// <summary>主課程頁在原站的相對路徑，例如 <c>2612/261210-cloudberry-garden.html</c>。</summary>
    public required string SourcePath { get; set; }

    /// <summary>
    /// 課程圖片在原站的相對路徑（取自主課程頁的 og:image）。只用來下載到本機，不可直接給前端外連；
    /// 下載後的本機路徑在 <see cref="ImageLocalPath"/>，由 API 提供。
    /// </summary>
    public string? ImageSourcePath { get; set; }

    /// <summary>課程圖片下載後在媒體資料夾內的相對路徑，例如 <c>images/2612/261210-cloudberry-garden1.jpg</c>；尚未下載為 null。</summary>
    public string? ImageLocalPath { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>課文（各難度）是否已解析完成。</summary>
    public LessonContentStatus ContentStatus { get; set; } = LessonContentStatus.Pending;

    /// <summary>課文解析失敗的原因（<see cref="LessonContentStatus.Failed"/> 時才有）。</summary>
    public string? ContentError { get; set; }

    /// <summary>音檔與圖片是否已下載到本機。</summary>
    public LessonMediaStatus MediaStatus { get; set; } = LessonMediaStatus.Pending;

    /// <summary>音檔或圖片下載失敗的原因（<see cref="LessonMediaStatus.Failed"/> 時才有）。</summary>
    public string? MediaError { get; set; }

    /// <summary>各難度的課文（Easier 課 Level 0–3、Harder 課 Level 4–6）。</summary>
    public List<LessonLevel> Levels { get; set; } = [];

    public List<LessonVocabulary> Vocabulary { get; set; } = [];
    public VocabularyStatus VocabularyStatus { get; set; } = VocabularyStatus.Pending;
    public string? VocabularyError { get; set; }

    /// <summary>這一課的練習（全家共用）；原站沒有某種練習頁時就不會有那一種。</summary>
    public List<Exercise> Exercises { get; set; } = [];
    public ExerciseStatus ExerciseStatus { get; set; } = ExerciseStatus.Pending;

    /// <summary>練習抓取或解析失敗的原因（<see cref="ExerciseStatus.Failed"/> 時才有）。</summary>
    public string? ExerciseError { get; set; }

    /// <summary>已下載到本機的聽力音檔：每個難度（Level）各 5 種語速，主課程頁（Level 3／6）的中速另有北美／英國口音。</summary>
    public List<LessonAudio> Audios { get; set; } = [];
}

public enum LessonMediaStatus
{
    /// <summary>還沒下載音檔與圖片。</summary>
    Pending,

    /// <summary>聽力頁列出的音檔與課程圖片都已下載到本機。</summary>
    Ready,

    /// <summary>有音檔或圖片抓取失敗，原因在 <see cref="Lesson.MediaError"/>；已下載的檔案保留，下次同步只補抓缺的。</summary>
    Failed,
}

/// <summary>某一課下載到本機的一個音檔（一種語速／口音）。檔案存在媒體資料夾，資料庫只記相對路徑。</summary>
public sealed class LessonAudio
{
    public int Id { get; set; }
    public int LessonId { get; set; }

    /// <summary>這個音檔屬於哪個難度（Level 0–6）；主課程頁的音檔是 Easier 課的 Level 3、Harder 課的 Level 6。</summary>
    public int Level { get; set; }

    /// <summary>語速／口音種類。</summary>
    public AudioKind Kind { get; set; }

    /// <summary>相對於媒體資料夾的本機路徑，例如 <c>audio/2612/261210-cloudberry-garden-a.mp3</c>。</summary>
    public required string LocalPath { get; set; }

    public long SizeBytes { get; set; }
}

public enum LessonContentStatus
{
    /// <summary>還沒抓取或解析課文。</summary>
    Pending,

    /// <summary>所有難度的課文都已解析。</summary>
    Ready,

    /// <summary>課文抓取或解析失敗，原因在 <see cref="Lesson.ContentError"/>。</summary>
    Failed,
}

/// <summary>某一課某個難度的課文。</summary>
public sealed class LessonLevel
{
    public int Id { get; set; }
    public int LessonId { get; set; }

    /// <summary>難度 0–6。</summary>
    public int Level { get; set; }

    /// <summary>課文段落（純文字，已去除廣告與宣傳）。</summary>
    public List<string> Paragraphs { get; set; } = [];

    public int WordCount { get; set; }
}
