namespace TShockPlrExporter;

/// <summary>跟踪后台任务；关闭只发取消信号，绝不在游戏主线程等待后台任务。</summary>
internal sealed class OperationLifetime : IDisposable
{
    private readonly object gate = new();
    private readonly CancellationTokenSource shutdown = new();
    private Task? activeTask;
    private bool stopped;
    private bool cancellationCompleted;
    private bool disposed;

    public Task Start(Func<CancellationToken, Task> operation)
    {
        lock (gate)
        {
            if (stopped)
            {
                throw new InvalidOperationException("插件正在卸载，不能开始玩家存档任务。");
            }

            if (activeTask is { IsCompleted: false })
            {
                throw new InvalidOperationException("已有玩家存档任务正在执行。");
            }

            CancellationToken token = shutdown.Token;
            Task task = Task.Run(() => operation(token), CancellationToken.None);
            activeTask = task;
            _ = task.ContinueWith(_ => TryDispose(), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
            return task;
        }
    }

    public Task? Stop()
    {
        lock (gate)
        {
            if (stopped)
            {
                return activeTask;
            }

            stopped = true;
        }

        // 不在锁内触发回调；取消完成前，任务的收尾不会释放 CancellationTokenSource。
        shutdown.Cancel();
        lock (gate)
        {
            cancellationCompleted = true;
            TryDisposeUnderLock();
            return activeTask;
        }
    }

    public void Dispose()
    {
        Stop();
    }

    private void TryDispose()
    {
        lock (gate)
        {
            TryDisposeUnderLock();
        }
    }

    private void TryDisposeUnderLock()
    {
        if (stopped && cancellationCompleted && !disposed && (activeTask is null || activeTask.IsCompleted))
        {
            disposed = true;
            shutdown.Dispose();
        }
    }
}
