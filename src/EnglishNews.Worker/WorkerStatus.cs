namespace EnglishNews.Worker;

/// <summary>排程元件目前的狀態，供健康檢查端點回報。</summary>
public interface IWorkerStatus
{
    bool IsRunning { get; }
}

internal sealed class WorkerStatus : IWorkerStatus
{
    private volatile bool _running;

    public bool IsRunning => _running;

    public void Set(bool running) => _running = running;
}
