using EnglishNews.Core.Lessons;

namespace EnglishNews.Core.Exercises;

/// <summary>
/// 練習的種類。後續的題型在這裡加上去，並在 <see cref="ExerciseKinds"/> 登記規則。
/// 數值固定寫死（不依宣告順序），多張票各自新增題型時才不會互相撞號；資料庫存的就是這個數值，不能改。
/// </summary>
public enum ExerciseKind
{
    /// <summary>動詞時態填空（Hot Potatoes JCloze，<c>-grammar.html</c>）。</summary>
    VerbTense = 0,

    WordPairs = 1,
    ParagraphChoiceA = 2,
    ParagraphChoiceB = 3,

    /// <summary>聽寫：10 句，每句一個單句音檔，答案句在 <c>-dictations.html</c>。</summary>
    Dictation = 10,

    /// <summary>聽音拼字：12 個字，一個音檔，Hot Potatoes JCloze（<c>-spelling.html</c>）。</summary>
    Spelling = 11,

    /// <summary>去掉字母還原：整篇課文的字母都去掉，聽音檔還原每一句（TexToys Rhubarb，<c>-rb.html</c>）。</summary>
    NoLetters = 12,
    /// <summary>討論題重組問句（<c>-q.html</c>）。</summary>
    DiscussionQuestions = 20,

    // ── 主課程頁上的練習（答案取自 PDF 的 ANSWERS，或由課文推出；見 MainPageExerciseParser） ──

    /// <summary>單字配對（主課程頁 Vocabulary 表；答案在 PDF）。</summary>
    VocabularyMatch = 40,

    /// <summary>同義字配對（<c>#before-reading-listening</c>；答案在 PDF）。</summary>
    SynonymMatch = 41,

    /// <summary>片語配對（<c>#before-reading-listening</c>；答案由課文推出，可能不只一個）。</summary>
    PhraseMatch = 42,

    /// <summary>是非題（<c>#before-reading-listening</c>；答案在 PDF）。</summary>
    TrueFalse = 43,

    /// <summary>閱讀選擇題（<c>#multiple-choice-quiz</c>；答案在 PDF）。</summary>
    ReadingQuiz = 44,

    /// <summary>聽力選擇題（<c>#listening-guess-the-answers</c>；答案由課文推出）。</summary>
    ListeningChoice = 45,

    /// <summary>聽力填空（<c>#listening-fill-gaps</c>；答案由課文推出）。</summary>
    ListeningGap = 46,

    /// <summary>冠詞 a / an / the（Hot Potatoes 下拉選單填空，<c>-articles.html</c>）。</summary>
    Articles = 30,

    /// <summary>介系詞（Hot Potatoes 下拉選單填空，<c>-prepositions.html</c>）。</summary>
    Prepositions = 31,

    /// <summary>重組句子：把打亂的字詞排成正確的句子（<c>-jumble.html</c>）。</summary>
    Jumble = 32,
}

/// <summary>每種練習的規則：原站頁面後綴、對外的名稱（API 路徑與回傳值）與作答比對方式。</summary>
public static class ExerciseKinds
{
    /// <summary>目前同步時會抓取的練習（依畫面上的排列順序）。</summary>
    public static IReadOnlyList<ExerciseKind> All { get; } =
    [
        ExerciseKind.VerbTense, ExerciseKind.Articles, ExerciseKind.Prepositions, ExerciseKind.Jumble,
        ExerciseKind.WordPairs, ExerciseKind.ParagraphChoiceA, ExerciseKind.ParagraphChoiceB,
        ExerciseKind.Dictation, ExerciseKind.Spelling, ExerciseKind.NoLetters,
        ExerciseKind.DiscussionQuestions,
    ];

    /// <summary>主課程頁上的練習：題目在主課程頁（固定區塊 id），答案在 PDF 或由課文推出（依畫面上的排列順序）。</summary>
    public static IReadOnlyList<ExerciseKind> MainPage { get; } =
    [
        ExerciseKind.VocabularyMatch, ExerciseKind.SynonymMatch, ExerciseKind.PhraseMatch,
        ExerciseKind.TrueFalse, ExerciseKind.ReadingQuiz,
        ExerciseKind.ListeningChoice, ExerciseKind.ListeningGap,
    ];

    /// <summary>對外的名稱，例如 <c>verb-tense</c>。</summary>
    public static string Name(ExerciseKind kind) => kind switch
    {
        ExerciseKind.VerbTense => "verb-tense",
        ExerciseKind.WordPairs => "word-pairs",
        ExerciseKind.ParagraphChoiceA => "paragraph-choice-a",
        ExerciseKind.ParagraphChoiceB => "paragraph-choice-b",
        ExerciseKind.Dictation => "dictation",
        ExerciseKind.Spelling => "spelling",
        ExerciseKind.NoLetters => "no-letters",
        ExerciseKind.DiscussionQuestions => "discussion-questions",
        ExerciseKind.VocabularyMatch => "vocabulary-match",
        ExerciseKind.SynonymMatch => "synonym-match",
        ExerciseKind.PhraseMatch => "phrase-match",
        ExerciseKind.TrueFalse => "true-false",
        ExerciseKind.ReadingQuiz => "reading-quiz",
        ExerciseKind.ListeningChoice => "listening-choice",
        ExerciseKind.ListeningGap => "listening-gap",
        ExerciseKind.Articles => "articles",
        ExerciseKind.Prepositions => "prepositions",
        ExerciseKind.Jumble => "jumble",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// 練習頁在原站的相對路徑，例如 <c>2612/261210-slug-grammar.html</c>。
    /// 聽寫的是答案頁（<c>-dictations.html</c>）；每一句的聽寫頁（<c>-dictation-01.html</c>…）另用 <see cref="DictationPagePath"/>。
    /// </summary>
    public static string PagePath(LessonKey key, ExerciseKind kind) => kind switch
    {
        ExerciseKind.VerbTense => $"{key.Folder}/{key.BaseName}-grammar.html",
        ExerciseKind.WordPairs => $"{key.Folder}/{key.BaseName}-word-pairs.html",
        ExerciseKind.ParagraphChoiceA => $"{key.Folder}/{key.BaseName}-jc-a.html",
        ExerciseKind.ParagraphChoiceB => $"{key.Folder}/{key.BaseName}-jc-b.html",
        ExerciseKind.Dictation => $"{key.Folder}/{key.BaseName}-dictations.html",
        ExerciseKind.Spelling => $"{key.Folder}/{key.BaseName}-spelling.html",
        ExerciseKind.NoLetters => $"{key.Folder}/{key.BaseName}-rb.html",
        ExerciseKind.DiscussionQuestions => $"{key.Folder}/{key.BaseName}-q.html",
        ExerciseKind.Articles => $"{key.Folder}/{key.BaseName}-articles.html",
        ExerciseKind.Prepositions => $"{key.Folder}/{key.BaseName}-prepositions.html",
        ExerciseKind.Jumble => $"{key.Folder}/{key.BaseName}-jumble.html",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>聽寫每一句有幾句（原站固定 10 句）。</summary>
    public const int DictationSentenceCount = 10;

    /// <summary>某一句聽寫頁（第 <paramref name="number"/> 句，從 1 起算）的相對路徑，例如 <c>2612/261210-slug-dictation-01.html</c>。</summary>
    public static string DictationPagePath(LessonKey key, int number) => $"{key.Folder}/{key.BaseName}-dictation-{number:00}.html";

    /// <summary>某一句聽寫單句音檔照原站命名規則的相對路徑，例如 <c>2612/261210-slug-01.mp3</c>（聽寫頁沒有提供連結時的備用）。</summary>
    public static string DictationAudioPath(LessonKey key, int number) => $"{key.Folder}/{key.BaseName}-{number:00}.mp3";

    /// <summary>這種練習的作答是整句話（逐字比對、標出錯字），而不是單一格子的答案。</summary>
    public static bool IsSentence(ExerciseKind kind) => kind is ExerciseKind.Dictation or ExerciseKind.NoLetters;
}
