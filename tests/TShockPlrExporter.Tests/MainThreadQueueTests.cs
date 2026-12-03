using System.Collections;
using System.Diagnostics;
using System.Reflection;
using TShockPlrExporter.Exporting;
using Xunit;

namespace TShockPlrExporter.Tests;

public class MainThreadQueueTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PendingTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly FieldInfo PendingField = typeof(MainThreadQueue).GetField(
        "pending", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("找不到主线程队列字段。");

    [Fact]
    public async Task Invoke_RunsActionWhenDrained()
    {
        MainThreadQueue queue = new();
        int executed = 0;
        Task invocation = StartWorker(() => queue.Invoke(() => executed++, TestTimeout));

        try
        {
            await WaitForPendingAsync(queue);
            queue.Drain();
            await invocation.WaitAsync(TestTimeout);
            Assert.Equal(1, executed);
        }
        finally
        {
            queue.Shutdown();
        }
    }

    [Fact]
    public async Task InvokeTimeout_CancelsPendingAction()
    {
        MainThreadQueue queue = new();
        int executed = 0;
        Task invocation = StartWorker(() => queue.Invoke(() => executed++, PendingTimeout));

        await Assert.ThrowsAsync<TimeoutException>(() => invocation.WaitAsync(TestTimeout));
        Assert.True(invocation.IsCompleted, "必须是 Invoke 自身超时，而非测试保护期限到期。");
        queue.Drain();
        Assert.Equal(0, executed);
    }

    [Fact]
    public async Task InvokeTimeout_RunningActionWaitsUntilFinished()
    {
        MainThreadQueue queue = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Thread> caller = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new();
        int executed = 0;
        Task invocation = StartWorker(
            () => queue.Invoke(
                () =>
                {
                    started.TrySetResult();
                    WaitForRelease(release);
                    executed++;
                },
                PendingTimeout),
            caller);
        Task? drainer = null;

        try
        {
            await WaitForPendingAsync(queue);
            drainer = StartWorker(queue.Drain);
            await started.Task.WaitAsync(TestTimeout);

            // 先观察调用方已经进入 Wait，再让后加入项超时，证明运行项的等待期限已过去。
            await WaitForCallerBlockedAsync(await caller.Task.WaitAsync(TestTimeout));
            await WaitForAnotherPendingTimeoutAsync(queue);
            Assert.False(invocation.IsCompleted);
            Assert.Equal(0, executed);

            release.Set();
            await invocation.WaitAsync(TestTimeout);
            await drainer.WaitAsync(TestTimeout);
            Assert.Equal(1, executed);
        }
        finally
        {
            release.Set();
            queue.Shutdown();
            if (drainer is not null)
            {
                await drainer.WaitAsync(TestTimeout);
            }
        }
    }

    [Fact]
    public async Task Invoke_PropagatesActionException()
    {
        MainThreadQueue queue = new();
        InvalidOperationException expected = new("测试工作项异常");
        Task invocation = StartWorker(() => queue.Invoke(() => throw expected, TestTimeout));

        try
        {
            await WaitForPendingAsync(queue);
            queue.Drain();
            InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
                () => invocation.WaitAsync(TestTimeout));
            Assert.Same(expected, actual);
        }
        finally
        {
            queue.Shutdown();
        }
    }

    [Fact]
    public async Task InvokeTimeout_RunningActionStillPropagatesException()
    {
        MainThreadQueue queue = new();
        InvalidOperationException expected = new("期限过后工作项异常");
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Thread> caller = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new();
        Task invocation = StartWorker(
            () => queue.Invoke(
                () =>
                {
                    started.TrySetResult();
                    WaitForRelease(release);
                    throw expected;
                },
                PendingTimeout),
            caller);
        Task? drainer = null;

        try
        {
            await WaitForPendingAsync(queue);
            drainer = StartWorker(queue.Drain);
            await started.Task.WaitAsync(TestTimeout);
            await WaitForCallerBlockedAsync(await caller.Task.WaitAsync(TestTimeout));
            await WaitForAnotherPendingTimeoutAsync(queue);
            Assert.False(invocation.IsCompleted);

            release.Set();
            InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
                () => invocation.WaitAsync(TestTimeout));
            Assert.Same(expected, actual);
            await drainer.WaitAsync(TestTimeout);
        }
        finally
        {
            release.Set();
            queue.Shutdown();
            if (drainer is not null)
            {
                await drainer.WaitAsync(TestTimeout);
            }
        }
    }

    [Fact]
    public async Task Shutdown_WakesPendingInvocationAndIsIdempotent()
    {
        MainThreadQueue queue = new();
        int executed = 0;
        Task invocation = StartWorker(() => queue.Invoke(() => executed++, Timeout.InfiniteTimeSpan));

        try
        {
            await WaitForPendingAsync(queue);
            queue.Shutdown();
            queue.Shutdown();
            await Assert.ThrowsAsync<InvalidOperationException>(() => invocation.WaitAsync(TestTimeout));
            queue.Drain();
            Assert.Equal(0, executed);
        }
        finally
        {
            queue.Shutdown();
        }
    }

    [Fact]
    public void Shutdown_RejectsNewInvocationAndSilentlyDropsNotifications()
    {
        MainThreadQueue queue = new();
        int executed = 0;
        queue.Enqueue(() => executed++);

        queue.Shutdown();
        queue.Enqueue(() => executed++);
        Assert.Throws<InvalidOperationException>(
            () => queue.Invoke(() => executed++, Timeout.InfiniteTimeSpan));
        queue.Drain();
        Assert.Equal(0, executed);
    }

    [Fact]
    public async Task Shutdown_ConcurrentInvocationsCannotRemainPending()
    {
        MainThreadQueue queue = new();
        using ManualResetEventSlim start = new();
        using CountdownEvent ready = new(8);
        Task[] invocations = new Task[8];
        int executed = 0;
        for (int index = 0; index < invocations.Length; index++)
        {
            invocations[index] = StartWorker(
                () =>
                {
                    ready.Signal();
                    WaitForRelease(start);
                    queue.Invoke(() => Interlocked.Increment(ref executed), Timeout.InfiniteTimeSpan);
                });
        }

        try
        {
            Assert.True(ready.Wait(TestTimeout), "并发调用方没有及时到达启动屏障。");
            start.Set();
            await WaitForPendingAsync(queue);
            queue.Shutdown();

            foreach (Task invocation in invocations)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => invocation.WaitAsync(TestTimeout));
            }

            queue.Drain();
            Assert.Equal(0, executed);
        }
        finally
        {
            start.Set();
            queue.Shutdown();
        }
    }

    [Fact]
    public async Task Shutdown_DoesNotWaitForRunningActionOrCancelItsCompletion()
    {
        MainThreadQueue queue = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new();
        int executed = 0;
        Task invocation = StartWorker(() => queue.Invoke(
            () =>
            {
                started.TrySetResult();
                WaitForRelease(release);
                executed++;
            },
            Timeout.InfiniteTimeSpan));
        Task? drainer = null;

        try
        {
            await WaitForPendingAsync(queue);
            drainer = StartWorker(queue.Drain);
            await started.Task.WaitAsync(TestTimeout);
            Task shutdown = StartWorker(
                () =>
                {
                    queue.Shutdown();
                    queue.Shutdown();
                });
            await shutdown.WaitAsync(TestTimeout);
            Assert.False(invocation.IsCompleted);
            Assert.False(drainer.IsCompleted);

            release.Set();
            await invocation.WaitAsync(TestTimeout);
            await drainer.WaitAsync(TestTimeout);
            Assert.Equal(1, executed);
        }
        finally
        {
            release.Set();
            queue.Shutdown();
            if (drainer is not null)
            {
                await drainer.WaitAsync(TestTimeout);
            }
        }
    }

    [Fact]
    public async Task CancellationToken_CancelsPendingInvocationImmediately()
    {
        MainThreadQueue queue = new();
        using CancellationTokenSource cancellation = new();
        int executed = 0;
        Task invocation = StartWorker(() => queue.Invoke(
            () => executed++, Timeout.InfiniteTimeSpan, cancellation.Token));

        try
        {
            await WaitForPendingAsync(queue);
            cancellation.Cancel();
            OperationCanceledException exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => invocation.WaitAsync(TestTimeout));
            Assert.Equal(cancellation.Token, exception.CancellationToken);
            queue.Drain();
            Assert.Equal(0, executed);
        }
        finally
        {
            queue.Shutdown();
        }
    }

    [Fact]
    public void CancellationToken_AlreadyCanceledDoesNotRunAction()
    {
        MainThreadQueue queue = new();
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        int executed = 0;

        Assert.ThrowsAny<OperationCanceledException>(() => queue.Invoke(
            () => executed++, Timeout.InfiniteTimeSpan, cancellation.Token));
        queue.Drain();
        Assert.Equal(0, executed);
    }

    [Fact]
    public async Task CancellationToken_RunningActionWaitsUntilFinished()
    {
        MainThreadQueue queue = new();
        using CancellationTokenSource cancellation = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new();
        int executed = 0;
        Task invocation = StartWorker(() => queue.Invoke(
            () =>
            {
                started.TrySetResult();
                WaitForRelease(release);
                executed++;
            },
            Timeout.InfiniteTimeSpan,
            cancellation.Token));
        Task? drainer = null;

        try
        {
            await WaitForPendingAsync(queue);
            drainer = StartWorker(queue.Drain);
            await started.Task.WaitAsync(TestTimeout);
            cancellation.Cancel();
            await WaitForAnotherPendingTimeoutAsync(queue);
            Assert.False(invocation.IsCompleted);
            Assert.Equal(0, executed);

            release.Set();
            await invocation.WaitAsync(TestTimeout);
            await drainer.WaitAsync(TestTimeout);
            Assert.Equal(1, executed);
        }
        finally
        {
            release.Set();
            queue.Shutdown();
            if (drainer is not null)
            {
                await drainer.WaitAsync(TestTimeout);
            }
        }
    }

    [Fact]
    public async Task Drain_ConcurrentAndReentrantCallsDoNotRunActionsInParallel()
    {
        MainThreadQueue queue = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new();
        int executed = 0;
        queue.Enqueue(
            () =>
            {
                // 同线程重入也不能提前执行下一个项。
                queue.Drain();
                started.TrySetResult();
                WaitForRelease(release);
                executed++;
            });
        queue.Enqueue(() => executed++);
        Task drainer = StartWorker(queue.Drain);

        try
        {
            await started.Task.WaitAsync(TestTimeout);
            await StartWorker(queue.Drain).WaitAsync(TestTimeout);
            Assert.Equal(0, executed);

            release.Set();
            await drainer.WaitAsync(TestTimeout);
            Assert.Equal(2, executed);
        }
        finally
        {
            release.Set();
            queue.Shutdown();
            await drainer.WaitAsync(TestTimeout);
        }
    }

    [Fact]
    public void Drain_IsolatesNotificationExceptions()
    {
        MainThreadQueue queue = new();
        int executed = 0;
        queue.Enqueue(() => throw new InvalidOperationException("测试通知异常"));
        queue.Enqueue(() => executed++);

        queue.Drain();
        Assert.Equal(1, executed);
    }

    private static Task StartWorker(Action action, TaskCompletionSource<Thread>? caller = null)
    {
        // 独立线程避免屏障内的同步 Invoke 占满线程池，影响测试自身调度。
        return Task.Factory.StartNew(
            () =>
            {
                caller?.TrySetResult(Thread.CurrentThread);
                action();
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private static async Task WaitForCallerBlockedAsync(Thread caller)
    {
        // 入队不代表调用方已经启动超时等待；观察真实阻塞，避免抢占调度造成假通过。
        Stopwatch deadline = Stopwatch.StartNew();
        while ((caller.ThreadState & System.Threading.ThreadState.WaitSleepJoin) == 0)
        {
            if (deadline.Elapsed >= TestTimeout)
            {
                throw new TimeoutException("后台调用没有及时进入阻塞等待。");
            }

            await Task.Delay(1);
        }
    }

    private static async Task WaitForPendingAsync(MainThreadQueue queue)
    {
        // 只观察已有私有队列，不为测试增加生产 API；等待真实入队条件而非猜测线程启动时刻。
        ICollection pending = Assert.IsAssignableFrom<ICollection>(PendingField.GetValue(queue));
        Stopwatch deadline = Stopwatch.StartNew();
        while (pending.Count == 0)
        {
            if (deadline.Elapsed >= TestTimeout)
            {
                throw new TimeoutException("后台调用没有及时入队。");
            }

            await Task.Delay(1);
        }
    }

    private static async Task WaitForAnotherPendingTimeoutAsync(MainThreadQueue queue)
    {
        Task timeout = StartWorker(() => queue.Invoke(() => { }, PendingTimeout));
        await Assert.ThrowsAsync<TimeoutException>(() => timeout.WaitAsync(TestTimeout));
        Assert.True(timeout.IsCompleted, "必须观察到后加入工作项自己的排队超时。");
    }

    private static void WaitForRelease(ManualResetEventSlim release)
    {
        Assert.True(release.Wait(TestTimeout), "测试屏障没有及时释放。");
    }
}
