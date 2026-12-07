using System.Collections.Concurrent;
using System.Windows.Automation;

namespace Snipit;

/// <summary>Dedicated STA thread for UI Automation (§11): UIA calls are slow and can block on hung apps.</summary>
internal sealed class UiaWorker : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private volatile bool _disposed;

    public UiaWorker()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Snipit.UIA" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ = RunAsync(() => AutomationElement.RootElement); // pre-warm (§1.3)
    }

    private void Loop()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            try { work(); }
            catch (Exception ex) { Log.Warn("UIA work item failed: " + ex.Message); }
        }
    }

    /// <summary>
    /// Queues a UIA call on the worker thread. A call queued after <see cref="Dispose"/> (or
    /// while the queue is closing) returns a cancelled task rather than throwing synchronously,
    /// so shutdown races surface as a cancel the pickers already handle.
    /// </summary>
    public Task<T> RunAsync<T>(Func<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_disposed)
        {
            tcs.TrySetCanceled();
            return tcs.Task;
        }
        try
        {
            _queue.Add(() =>
            {
                if (_disposed || tcs.Task.IsCompleted) return;
                try { tcs.TrySetResult(func()); }
                catch (Exception ex) { tcs.TrySetException(ex); }
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // CompleteAdding raced the Add: treat it as the shutdown cancel it is.
            tcs.TrySetCanceled();
        }
        return tcs.Task;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
    }
}
