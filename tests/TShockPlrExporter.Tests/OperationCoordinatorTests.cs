using TShockPlrExporter;
using TShockPlrExporter.Data;
using Xunit;

namespace TShockPlrExporter.Tests;

public class OperationCoordinatorTests
{
    [Fact]
    public void TaskLease_ExcludesOtherInstancesUntilReleased()
    {
        OperationCoordinator coordinator = new();
        IDisposable lease = coordinator.StartTask();
        Assert.Throws<InvalidOperationException>(() => coordinator.StartTask());
        lease.Dispose();
        lease.Dispose();
        using IDisposable next = coordinator.StartTask();
    }

    [Fact]
    public void ImportLease_BlocksIdAndNameUntilDisposed()
    {
        OperationCoordinator coordinator = new();
        ExportAccount account = new(12, "Alice");
        using (IDisposable lease = coordinator.ProtectImport(account))
        {
            Assert.True(coordinator.IsImporting(12));
            Assert.True(coordinator.IsImporting("aLiCe"));
            Assert.False(coordinator.IsImporting(13));
            Assert.False(coordinator.IsImporting("Bob"));
            Assert.Throws<InvalidOperationException>(() => coordinator.ProtectImport(account));
        }

        Assert.False(coordinator.IsImporting(12));
        Assert.False(coordinator.IsImporting("Alice"));
    }

    [Fact]
    public async Task Shutdown_PreventsNewTasksWithoutReleasingRunningTask()
    {
        using OperationLifetime lifetime = new();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task task = lifetime.Start(async token =>
        {
            started.TrySetResult();
            await release.Task;
            Assert.True(token.IsCancellationRequested);
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        _ = lifetime.Stop();
        Assert.Throws<InvalidOperationException>(() => StartStoppedLifetime(lifetime));
        Assert.False(task.IsCompleted);
        release.TrySetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static void StartStoppedLifetime(OperationLifetime lifetime)
    {
        _ = lifetime.Start(_ => Task.CompletedTask);
    }
}
