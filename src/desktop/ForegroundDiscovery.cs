namespace Ezdrop;

// Active only while the user is choosing an AirDrop recipient. Hiding the
// panel cancels its owned scan; receiving and active transfers are separate.
sealed class ForegroundDiscovery(Func<CancellationToken, Task> scan) : IDisposable
{
    readonly object sync = new();
    CancellationTokenSource? scope;
    Task current = Task.CompletedTask;
    bool wanted, disposed;
    public event Action<Exception>? Failed;

    public void SetActive(bool active, bool refresh = false)
    {
        lock (sync) {
            if (disposed) return;
            bool opening = active && !wanted;
            wanted = active;
            if (!wanted) { scope?.Cancel(); return; }
            if (scope == null && (opening || refresh)) Start();
        }
    }
    void Start()
    {
        var owner = scope = new CancellationTokenSource();
        current = Run(owner);
    }
    async Task Run(CancellationTokenSource owner)
    {
        // Defer until Start has published the task and scope.
        await Task.Yield();
        try {
            owner.Token.ThrowIfCancellationRequested();
            await scan(owner.Token);
        }
        catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
        catch (Exception error) { if (!owner.IsCancellationRequested) Failed?.Invoke(error); }
        finally {
            lock (sync) {
                bool reopenedDuringCancellation = wanted && owner.IsCancellationRequested;
                scope = null;
                owner.Dispose();
                if (reopenedDuringCancellation && !disposed) Start();
            }
        }
    }
    public async Task StopAsync()
    {
        Task stopped;
        lock (sync) { wanted = false; scope?.Cancel(); stopped = current; }
        await stopped;
    }
    internal Task Current { get { lock (sync) return current; } }
    public void Dispose()
    {
        lock (sync) { disposed = true; wanted = false; scope?.Cancel(); }
    }
}
