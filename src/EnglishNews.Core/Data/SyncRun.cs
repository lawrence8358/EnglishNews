namespace EnglishNews.Core.Data;

/// <summary>同步的觸發方式。</summary>
public enum SyncTrigger
{
    Scheduled,
    Manual,

    /// <summary>管理員指定月份補抓舊課程。</summary>
    Backfill,
}

public enum SyncRunStatus
{
    Running,

    /// <summary>全部完成，沒有失敗項目。</summary>
    Succeeded,

    /// <summary>有部分課程失敗，其餘照常完成。</summary>
    CompletedWithErrors,

    /// <summary>整次同步失敗（例如 RSS 讀不到、站台重新啟動而中斷）。</summary>
    Failed,
}

/// <summary>一次同步的紀錄。</summary>
public sealed class SyncRun
{
    public int Id { get; set; }
    public SyncTrigger Trigger { get; set; }
    public SyncRunStatus Status { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public int NewLessonCount { get; set; }

    /// <summary>補抓的月份（<c>yyyy-MM</c>，只有 <see cref="SyncTrigger.Backfill"/> 才有）。</summary>
    public string? TargetMonth { get; set; }

    public List<SyncFailure> Failures { get; set; } = [];
}

/// <summary>同步中失敗的項目（一課或 RSS）與原因。</summary>
public sealed class SyncFailure
{
    public int Id { get; set; }
    public int SyncRunId { get; set; }

    /// <summary>失敗的項目，通常是原站網址。</summary>
    public required string Item { get; set; }

    public required string Reason { get; set; }
}
