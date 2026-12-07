namespace Snipit.Core;

/// <summary>
/// A bounded undo/redo history whose limit is <em>bytes</em>, not steps (Core, no Windows).
/// Each entry costs the memory its state actually holds, weighted by a caller-supplied
/// measure, and the oldest entries are evicted when the total goes over budget, so a
/// multi-monitor capture cannot grow the editor's history past a fixed ceiling.
/// </summary>
/// <remarks>
/// The newest entry is always kept even if it alone exceeds the budget: the last edit must
/// stay undoable, and a single state is the smallest history possible. Eviction is oldest
/// first, which is also the cheapest entry to lose.
/// </remarks>
public sealed class UndoBudget<T>
{
    /// <summary>Default ceiling for the editor's history (whole-image pixel effects dominate the cost).</summary>
    public const long DefaultBytes = 512L * 1024 * 1024;

    private readonly LinkedList<(T State, long Bytes)> _undo = new();
    private readonly LinkedList<(T State, long Bytes)> _redo = new();
    private long _undoBytes, _redoBytes;

    public UndoBudget(long budgetBytes = DefaultBytes)
    {
        BudgetBytes = Math.Max(1, budgetBytes);
    }

    /// <summary>The ceiling the history is held to, in bytes.</summary>
    public long BudgetBytes { get; }

    /// <summary>
    /// Called for each entry the budget throws away (over budget, or a redo branch that can no
    /// longer be reached), so the owner can release memory the state was charged for.
    /// </summary>
    public Action<T>? Evicted { get; set; }

    /// <summary>Charges an entry pushed without an explicit byte count (0 by default).</summary>
    public Func<T, long> Weigh { get; set; } = _ => 0;

    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public long UndoBytes => _undoBytes;
    public long RedoBytes => _redoBytes;
    public long TotalBytes => _undoBytes + _redoBytes;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Records a state to return to. Pushing anything makes the redo states unreachable, so
    /// they are dropped (their bytes are released at the same moment).
    /// </summary>
    public void Push(T state, long bytes = -1)
    {
        long weight = Weight(state, bytes);
        _undo.AddLast((state, weight));
        _undoBytes += weight;
        ClearRedo();
        Trim(_undo, ref _undoBytes);
    }

    /// <summary>
    /// Moves the newest undo state to redo and returns it, along with the state to put in its
    /// place (what the caller's model holds now).
    /// </summary>
    public bool TryUndo(Func<T> current, out T restored, long currentBytes = -1)
    {
        restored = default!;
        if (_undo.Count == 0) return false;
        var entry = _undo.Last!.Value;
        _undo.RemoveLast();
        _undoBytes -= entry.Bytes;
        T now = current();
        long weight = Weight(now, currentBytes);
        _redo.AddLast((now, weight));
        _redoBytes += weight;
        Trim(_redo, ref _redoBytes);
        restored = entry.State;
        return true;
    }

    /// <summary>Moves the newest redo state back to undo and returns it.</summary>
    public bool TryRedo(Func<T> current, out T restored, long currentBytes = -1)
    {
        restored = default!;
        if (_redo.Count == 0) return false;
        var entry = _redo.Last!.Value;
        _redo.RemoveLast();
        _redoBytes -= entry.Bytes;
        T now = current();
        long weight = Weight(now, currentBytes);
        _undo.AddLast((now, weight));
        _undoBytes += weight;
        Trim(_undo, ref _undoBytes);
        restored = entry.State;
        return true;
    }

    /// <summary>Drops the newest undo entry (a gesture that turned out to change nothing).</summary>
    public bool DropNewestUndo()
    {
        if (_undo.Count == 0) return false;
        _undoBytes -= _undo.Last!.Value.Bytes;
        _undo.RemoveLast();
        return true;
    }

    /// <summary>Forgets every state, releasing all the weight.</summary>
    public void Clear()
    {
        if (Evicted is { } evict)
        {
            foreach (var e in _undo) evict(e.State);
            foreach (var e in _redo) evict(e.State);
        }
        _undo.Clear();
        _redo.Clear();
        _undoBytes = 0;
        _redoBytes = 0;
    }

    private long Weight(T state, long bytes) => Math.Max(0, bytes >= 0 ? bytes : Weigh(state));

    private void ClearRedo()
    {
        if (Evicted is { } evict)
            foreach (var e in _redo) evict(e.State);
        _redo.Clear();
        _redoBytes = 0;
    }

    private void Trim(LinkedList<(T State, long Bytes)> stack, ref long total)
    {
        while (stack.Count > 1 && total > BudgetBytes)
        {
            total -= stack.First!.Value.Bytes;
            Evicted?.Invoke(stack.First!.Value.State);
            stack.RemoveFirst();
        }
    }
}
