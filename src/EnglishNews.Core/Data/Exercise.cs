using EnglishNews.Core.Exercises;

namespace EnglishNews.Core.Data;

/// <summary>
/// 一課的一種練習（例如動詞時態填空），全家共用一份。題目與標準答案在 <see cref="Questions"/>；
/// API 給前端的題目不含答案，答案只在批改時使用。
/// </summary>
public sealed class Exercise
{
    public int Id { get; set; }
    public int LessonId { get; set; }
    public ExerciseKind Kind { get; set; }

    /// <summary>練習頁在原站的相對路徑，例如 <c>2612/261210-cloudberry-garden-grammar.html</c>。</summary>
    public required string SourcePath { get; set; }

    /// <summary>題目說明裡的字庫（動詞時態填空是要變化的原形動詞，依空格順序）；配對題是右欄的選項（依原站 a、b、c… 順序）。</summary>
    public List<string> WordBank { get; set; } = [];

    /// <summary>最後一題之後的課文（填空題的結尾）。</summary>
    public string Ending { get; set; } = string.Empty;

    /// <summary>
    /// 至少一題解析到答案時為 true。整個練習都沒有答案時顯示「此題沒有答案」，不能對答案、也不計入進度；
    /// 只有部分題目沒有答案時照常作答，那幾題批改時標示「此題沒有答案」，不算對也不算錯。
    /// </summary>
    public bool HasAnswers { get; set; }

    /// <summary>
    /// 整個練習共用的音檔（聽音拼字：一個音檔把 12 個字各念兩次），媒體資料夾內的相對路徑；沒有或還沒下載時為 null。
    /// 每題各自的音檔（聽寫）在 <see cref="ExerciseQuestion.AudioPath"/>。
    /// </summary>
    public string? AudioPath { get; set; }

    /// <summary>
    /// 有題目對應不到答案時的原因（例如 PDF 找不到這個練習的答案、課文中對不到這一格）；全部都有答案時為 null。
    /// 同樣的原因也寫進同步紀錄。
    /// </summary>
    public string? AnswerProblem { get; set; }

    public List<ExerciseQuestion> Questions { get; set; } = [];
}

/// <summary>練習裡的一題（填空題的一個空格）。</summary>
public sealed class ExerciseQuestion
{
    public int Id { get; set; }
    public int ExerciseId { get; set; }

    /// <summary>題號，從 0 起算，依原站順序。</summary>
    public int Position { get; set; }

    /// <summary>題目文字：填空題是上一個空格之後到這個空格之前的課文，段落換行以 <c>\n</c> 表示。</summary>
    public string Prompt { get; set; } = string.Empty;

    /// <summary>提示（動詞時態填空是要變化的原形動詞）；沒有時為 null。</summary>
    public string? Hint { get; set; }

    /// <summary>
    /// 供選詞的選項，不表示哪一個是正確答案；自由填空時為空。
    /// 選擇題、是非題是這一題自己的選項（依原站順序）；配對題的選項是練習的 <see cref="Exercise.WordBank"/>，這裡為空。
    /// </summary>
    public List<string> Options { get; set; } = [];

    /// <summary>固定接在作答後面的文字：重組句子的句尾標點（作答是排好的字詞加上它）；其他題型為空字串。冠詞、介系詞的 <see cref="Options"/> 是下拉選項，重組句子的是要排列的字詞。</summary>
    public string Suffix { get; set; } = string.Empty;

    /// <summary>空格之後的文字（聽音拼字一行裡空格後面的部分，例如 <c>-after location</c>）；沒有時為空字串。</summary>
    public string After { get; set; } = string.Empty;

    /// <summary>這一題的單句音檔（聽寫），媒體資料夾內的相對路徑；沒有或還沒下載時為 null。</summary>
    public string? AudioPath { get; set; }

    /// <summary>所有可接受的標準答案；解析不到時為空（此題沒有答案）。</summary>
    public List<string> Answers { get; set; } = [];
}

/// <summary>練習是否已整理好：Pending 尚未抓取，Ready 已整理（有些課可能沒有某種練習），Failed 抓取或解析失敗。</summary>
public enum ExerciseStatus { Pending, Ready, Failed }

/// <summary>成員交出的一次作答，依成員保存；每次提交一筆，課程頁顯示最近一次。</summary>
public sealed class ExerciseAttempt
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public int ExerciseId { get; set; }
    public DateTime SubmittedAt { get; set; }

    /// <summary>每一題的作答，依題號排列（沒作答為空字串）。</summary>
    public List<string> Responses { get; set; } = [];

    public int CorrectCount { get; set; }
    public int QuestionCount { get; set; }
}

/// <summary>成員的錯題：答錯的題目自動加入，同一題只有一筆（再錯一次累加次數、更新最後的作答）。</summary>
public sealed class ExerciseMistake
{
    public int MemberId { get; set; }
    public int QuestionId { get; set; }
    public ExerciseQuestion? Question { get; set; }

    /// <summary>最近一次答錯時的作答。</summary>
    public string LastResponse { get; set; } = string.Empty;

    public int WrongCount { get; set; }
    public int ConsecutiveCorrect { get; set; }
    public DateTime FirstWrongAt { get; set; }
    public DateTime LastWrongAt { get; set; }
}
