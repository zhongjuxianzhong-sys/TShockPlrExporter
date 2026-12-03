using TShockPlrExporter.Data;

namespace TShockPlrExporter;

/// <summary>跨插件实例保留任务与账号保护，避免旧实例收尾期间新实例开始写入。</summary>
internal sealed class OperationCoordinator
{
    private readonly object gate = new();
    private bool running;
    private ExportAccount? importing;

    public IDisposable StartTask()
    {
        lock (gate)
        {
            if (running)
            {
                throw new InvalidOperationException("已有玩家存档任务正在执行，请等它结束后再试。");
            }

            running = true;
            return new Lease(() =>
            {
                lock (gate)
                {
                    running = false;
                }
            });
        }
    }

    public IDisposable ProtectImport(ExportAccount account)
    {
        lock (gate)
        {
            if (importing is not null)
            {
                throw new InvalidOperationException("已有账号正在导入。");
            }

            importing = account;
            return new Lease(() =>
            {
                lock (gate)
                {
                    importing = null;
                }
            });
        }
    }

    public bool IsImporting(int accountId)
    {
        lock (gate)
        {
            return importing?.Id == accountId;
        }
    }

    public bool IsImporting(string name)
    {
        lock (gate)
        {
            return importing is not null && string.Equals(importing.Name, name, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed class Lease(Action release) : IDisposable
    {
        private Action? release = release;

        public void Dispose()
        {
            Interlocked.Exchange(ref release, null)?.Invoke();
        }
    }
}
