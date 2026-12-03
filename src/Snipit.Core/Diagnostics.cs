namespace Snipit.Core;

/// <summary>Severity of a structured diagnostic event.</summary>
public enum DiagLevel { Debug, Info, Warn, Error }

/// <summary>
/// One structured diagnostic event: what happened, where, how bad, and any dimensions
/// needed to reproduce it. Events are data, not formatted prose — the module and code
/// fields are stable so tests and log analysis can match on them.
/// </summary>
public sealed record DiagEvent(DateTimeOffset At, DiagLevel Level, string Module, string Code, string Message, IReadOnlyDictionary<string, string>? Data = null)
{
    public static DiagEvent Now(DiagLevel level, string module, string code, string message, IReadOnlyDictionary<string, string>? data = null) =>
        new(DateTimeOffset.Now, level, module, code, message, data);
}

/// <summary>
/// Thread-safe, in-process structured event channel with a bounded tail buffer: every
/// event is retained for <see cref="Snapshot"/> (making failures reproducible after the
/// fact) and delivered live to subscribers (wiring diagnostics into UI or tests).
/// Publishing never throws and never blocks on a slow subscriber: observer exceptions are
/// contained, and observers run on the publishing thread, so they must be quick.
/// </summary>
public sealed class DiagnosticLog
{
    private readonly object _gate = new();
    private readonly Queue<DiagEvent> _tail = new();
    private readonly List<Action<DiagEvent>> _subscribers = new();
    private readonly int _capacity;

    public DiagnosticLog(int capacity = 512) => _capacity = Math.Max(16, capacity);

    /// <summary>Subscribes to live events. Dispose to stop receiving.</summary>
    public IDisposable Subscribe(Action<DiagEvent> observer)
    {
        lock (_gate) _subscribers.Add(observer);
        return new Subscription(this, observer);
    }

    public void Publish(DiagEvent e)
    {
        Action<DiagEvent>[] subs;
        lock (_gate)
        {
            _tail.Enqueue(e);
            while (_tail.Count > _capacity) _tail.Dequeue();
            subs = [.. _subscribers];
        }
        foreach (var sub in subs)
        {
            try { sub(e); }
            catch { /* an observer must never break the publisher */ }
        }
    }

    /// <summary>The most recent events, oldest first (at most <paramref name="max"/>).</summary>
    public IReadOnlyList<DiagEvent> Snapshot(int max = 64)
    {
        lock (_gate) return [.. _tail.Skip(Math.Max(0, _tail.Count - Math.Max(1, max)))];
    }

    public void Clear() { lock (_gate) _tail.Clear(); }

    private sealed class Subscription(DiagnosticLog owner, Action<DiagEvent> observer) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate) owner._subscribers.Remove(observer);
        }
    }
}

/// <summary>The process-wide diagnostic channel. App logging publishes here; tests use their own instance.</summary>
public static class Diagnostics
{
    public static readonly DiagnosticLog Channel = new();
}
