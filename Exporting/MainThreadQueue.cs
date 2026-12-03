using System.Collections.Concurrent;
using TShockAPI;

namespace TShockPlrExporter.Exporting;

/// <summary>
/// 把工作项排队到 Terraria 主线程执行。
/// 导出流程整体运行在后台线程，但以下三件事必须回到主线程：
/// 发送聊天消息、采集在线玩家的独立 SSC 快照、以及回退保存路径里对
/// <see cref="Terraria.Main.ServerSideCharacter"/> 的临时改写。
/// </summary>
internal sealed class MainThreadQueue
{
    private enum ActionState
    {
        Pending,
        Running,
        Completed,
        Canceled
    }

    private sealed class PendingAction(
        Action action,
        TaskCompletionSource? completion = null,
        CancellationToken cancellationToken = default)
    {
        public Action Action { get; } = action;
        public TaskCompletionSource? Completion { get; } = completion;
        public CancellationToken CancellationToken { get; } = cancellationToken;
        public ActionState State { get; set; } = ActionState.Pending;
    }

    // 接受、入队、领取和取消共用同一把锁；业务 action 及注册释放均不在锁内执行。
    private readonly object gate = new();
    private readonly ConcurrentQueue<PendingAction> pending = new();
    private bool accepting = true;
    private bool draining;

    /// <summary>最后一次 <see cref="Drain"/> 的时刻（UTC ticks），用来判断主线程是否还在抽取队列。</summary>
    private long lastDrainTicks = DateTime.UtcNow.Ticks;

    /// <summary>
    /// 距离上一次主线程抽取队列过了多久。
    /// GameUpdate 钩子每帧都会调用 <see cref="Drain"/>，所以正常情况下这个值只有毫秒级；
    /// 一旦明显偏大，说明钩子没有运行，任何排进来的工作项都不会被执行。
    /// </summary>
    public TimeSpan SinceLastDrain =>
        new(Math.Max(0, DateTime.UtcNow.Ticks - Interlocked.Read(ref lastDrainTicks)));

    /// <summary>排入一个工作项，不等待其完成；关闭后静默丢弃通知。</summary>
    public void Enqueue(Action action)
    {
        lock (gate)
        {
            if (accepting)
            {
                pending.Enqueue(new PendingAction(action));
            }
        }
    }

    /// <summary>由主线程的 GameUpdate 钩子调用，执行当前排队的所有工作项。</summary>
    public void Drain()
    {
        // 心跳要无条件更新：队列为空同样说明主线程仍在正常抽取。
        Interlocked.Exchange(ref lastDrainTicks, DateTime.UtcNow.Ticks);

        lock (gate)
        {
            // 防止并发或同线程重入的 Drain 提前执行另一项，不等待正在运行的业务代码。
            if (draining)
            {
                return;
            }

            draining = true;
        }

        try
        {
            while (true)
            {
                PendingAction pendingAction;
                lock (gate)
                {
                    if (!pending.TryDequeue(out PendingAction? next))
                    {
                        return;
                    }

                    if (next.State != ActionState.Pending)
                    {
                        continue;
                    }

                    // 注册可能尚未完成或回调正在等锁，领取时仍须检查取消标记。
                    if (next.CancellationToken.IsCancellationRequested)
                    {
                        CancelPendingUnderLock(next);
                        continue;
                    }

                    next.State = ActionState.Running;
                    pendingAction = next;
                }

                Execute(pendingAction);
            }
        }
        finally
        {
            lock (gate)
            {
                draining = false;
            }
        }
    }

    /// <summary>
    /// 在主线程执行 <paramref name="action"/> 并阻塞等待其完成，异常会原样抛回调用方。
    /// 只能从后台线程调用；从主线程调用会自死锁。
    /// 超时和取消仅能撤回尚未开始的项；已经开始的 action 必须等待结束，不能脱离后台任务互斥。
    /// </summary>
    public void Invoke(Action action, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        // 在入队前校验，避免无效等待参数留下无人等待却仍可能执行的工作项。
        if (timeout != Timeout.InfiniteTimeSpan &&
            (timeout < TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue))
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PendingAction pendingAction = new(action, completion, cancellationToken);
        lock (gate)
        {
            if (!accepting)
            {
                throw new InvalidOperationException("插件正在卸载，主线程队列已关闭。");
            }

            cancellationToken.ThrowIfCancellationRequested();
            pending.Enqueue(pendingAction);
        }

        // 不创建/取消内部 CTS；注册由后台等待者在锁外释放，Shutdown 和 Drain 不 Dispose/等待回调。
        // 即使取消发生在入队和注册之间，Register 会补调回调；已经领取的项不会被回调中止。
        using CancellationTokenRegistration cancellationRegistration = cancellationToken.Register(
            () => CancelPending(pendingAction));

        bool completed;
        try
        {
            completed = completion.Task.Wait(timeout);
        }
        catch (AggregateException)
        {
            // Wait 会包装异常，GetAwaiter 保留业务原始异常（包括业务自己抛出的 AggregateException）。
            completion.Task.GetAwaiter().GetResult();
            return;
        }

        if (!completed)
        {
            CancelPending(pendingAction, new TimeoutException(
                "等待主线程执行超时。主线程队列已有 " +
                $"{SinceLastDrain.TotalSeconds:F1} 秒没有被抽取，服务器可能正在关闭、严重卡顿，" +
                "或者 GameUpdate 钩子没有运行。"));
        }

        // 若主线程先领取成功，超时/取消只能失效，后台调用继续阻塞到 action 完成或抛错。
        completion.Task.GetAwaiter().GetResult();
    }

    /// <summary>停止接受新工作项，唤醒未开始项的等待者；不阻止或等待正在执行的项结束。</summary>
    public void Shutdown()
    {
        lock (gate)
        {
            if (!accepting)
            {
                return;
            }

            accepting = false;
            while (pending.TryDequeue(out PendingAction? pendingAction))
            {
                CancelPendingUnderLock(pendingAction,
                    new InvalidOperationException("插件正在卸载，主线程队列已关闭。"));
            }
        }
    }

    private void CancelPending(PendingAction pendingAction, Exception? exception = null)
    {
        lock (gate)
        {
            CancelPendingUnderLock(pendingAction, exception);
        }
    }

    // 调用方必须持有 gate；取消与 Pending -> Running 只有一个能胜出。
    private static void CancelPendingUnderLock(PendingAction pendingAction, Exception? exception = null)
    {
        if (pendingAction.State != ActionState.Pending)
        {
            return;
        }

        pendingAction.State = ActionState.Canceled;
        if (exception is null)
        {
            pendingAction.Completion?.TrySetCanceled(pendingAction.CancellationToken);
        }
        else
        {
            pendingAction.Completion?.TrySetException(exception);
        }
    }

    private void Execute(PendingAction pendingAction)
    {
        Exception? failure = null;
        try
        {
            pendingAction.Action();
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        lock (gate)
        {
            pendingAction.State = ActionState.Completed;
            if (failure is null)
            {
                pendingAction.Completion?.TrySetResult();
            }
            else
            {
                pendingAction.Completion?.TrySetException(failure);
            }
        }

        if (failure is not null && pendingAction.Completion is null)
        {
            // 通知异常只能走日志；Invoke 异常已经原样交给后台等待者。
            try
            {
                TShock.Log.ConsoleError($"[TShockPlrExporter] 主线程工作项执行失败：{failure}");
            }
            catch
            {
                Console.WriteLine($"[TShockPlrExporter] 主线程工作项执行失败：{failure}");
            }
        }
    }
}
