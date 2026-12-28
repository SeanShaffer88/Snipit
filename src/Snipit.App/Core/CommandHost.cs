using Snipit.Core;

namespace Snipit;

/// <summary>
/// The one place user actions are wired and executed. Every tray item, launcher tile and
/// the Print Screen hotkey resolves to a command id registered here; <see cref="Run"/> is
/// the single choke point that isolates failures: a throwing handler, or an async handler
/// that fails later, is logged, published to the diagnostic channel and surfaced as one
/// contained notification — it can never crash the host or take the UI down with it.
/// Definitions live in the headless <see cref="CommandRegistry"/>; this class owns only
/// the bindings and the guard.
/// </summary>
internal sealed class CommandHost
{
    private sealed record Entry(CommandDef Def, Action? Sync, Func<Task>? Async, Func<CaptureLauncherOrigin, Task>? Contextual, Func<bool>? Enabled,
                                bool IsToggle, Func<bool>? Checked, Func<string?>? Title);

    private readonly CommandRegistry _registry = new();
    private readonly List<Entry> _entries = new();
    private readonly Action<string, string, string?> _notify;
    private int _inFlight;
    private bool _upgradeClosing;
    internal bool IsExecuting => Volatile.Read(ref _inFlight) != 0;
    internal void SealForUpgrade() => _upgradeClosing = true;

    public CommandHost(Action<string, string, string?> notify) => _notify = notify;

    public CommandRegistry Registry => _registry;

    public void Register(CommandDef def, Action run, Func<bool>? enabled = null,
                         bool isToggle = false, Func<bool>? isChecked = null, Func<string?>? title = null) =>
        Register(new Entry(def, run, null, null, enabled, isToggle, isChecked, title));

    public void Register(CommandDef def, Func<Task> run, Func<bool>? enabled = null,
                         Func<string?>? title = null) =>
        Register(new Entry(def, null, run, null, enabled, IsToggle: false, Checked: null, title));

    public void Register(CommandDef def, Func<CaptureLauncherOrigin, Task> run, Func<bool>? enabled = null,
                         Func<string?>? title = null) =>
        Register(new Entry(def, null, null, run, enabled, IsToggle: false, Checked: null, title));

    private void Register(Entry entry)
    {
        if (!_registry.Register(entry.Def))
        {
            Log.Warn($"Command id '{entry.Def.Id}' registered twice; keeping the first binding.");
            return;
        }
        _entries.Add(entry);
    }

    public IReadOnlyList<string> Categories => _entries.Select(e => e.Def.Category).Distinct().ToList();

    /// <summary>
    /// One command's row, by id, wherever it is in the catalog. Used for the menu's footer
    /// entries (Exit), which are drawn outside their category.
    /// </summary>
    public (CommandDef Def, bool Enabled, bool IsToggle, bool Checked, string Title)? Row(string id)
    {
        var e = _entries.FirstOrDefault(x => x.Def.Id == id);
        return e is null
            ? null
            : (e.Def, e.Enabled?.Invoke() ?? true, e.IsToggle, e.Checked?.Invoke() ?? false, e.Title?.Invoke() ?? e.Def.Title);
    }

    public IReadOnlyList<(CommandDef Def, bool Enabled, bool IsToggle, bool Checked, string Title)> Rows(string category) =>
        _entries.Where(e => e.Def.Category == category)
                .Select(e => (e.Def, e.Enabled?.Invoke() ?? true, e.IsToggle, e.Checked?.Invoke() ?? false, e.Title?.Invoke() ?? e.Def.Title))
                .ToList();

    public void Run(string id) => Run(id, default);

    public void Run(string id, CaptureLauncherOrigin origin)
    {
        if (_upgradeClosing) return;
        var entry = _entries.FirstOrDefault(e => e.Def.Id == id);
        if (entry is null)
        {
            Log.Warn($"Command '{id}' has no handler; ignored.");
            return;
        }
        Diagnostics.Channel.Publish(DiagEvent.Now(DiagLevel.Debug, "command", "run", id));
        try
        {
            if (entry.Contextual is { } contextual) FireObserved(entry.Def, () => contextual(origin));
            else if (entry.Async is { } run) FireObserved(entry.Def, run);
            else
            {
                Interlocked.Increment(ref _inFlight);
                try { entry.Sync?.Invoke(); } finally { Interlocked.Decrement(ref _inFlight); }
            }
        }
        catch (Exception ex)
        {
            ReportFailure(entry.Def, ex);
        }
    }

    private void FireObserved(CommandDef def, Func<Task> run)
    {
        Task task;
        Interlocked.Increment(ref _inFlight);
        try { task = run(); }
        catch (Exception ex) { Interlocked.Decrement(ref _inFlight); ReportFailure(def, ex); return; }
        // A command that returns a task reporting its failure later must tell the user exactly
        // like one that throws immediately; otherwise the menu item (or hotkey) just does nothing.
        // The upgrade guard must count outstanding operations only, including
        // successful and canceled tasks. Fault reporting remains conditional.
        _ = task.ContinueWith(t =>
        {
            Interlocked.Decrement(ref _inFlight);
            var error = t.Exception?.GetBaseException();
            if (error is null) return;
            var failure = Failure.Of("command", "async.failed", $"The action '{def.Title}' failed.", error);
            Log.Error(failure.ToString(), error);
            Diagnostics.Channel.Publish(DiagEvent.Now(DiagLevel.Error, "command", "async.failed", def.Id,
                new Dictionary<string, string> { ["detail"] = failure.Detail ?? "" }));
            _notify("Snipit", failure.Message + " It has been logged.", null);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void ReportFailure(CommandDef def, Exception ex)
    {
        var failure = Failure.Of("command", "run.failed", $"The action '{def.Title}' could not start.", ex, "Details are in the log.");
        Log.Error(failure.ToString(), ex);
        Diagnostics.Channel.Publish(DiagEvent.Now(DiagLevel.Error, "command", "run.failed", def.Id,
            new Dictionary<string, string> { ["detail"] = failure.Detail ?? "" }));
        _notify("Snipit", failure.Message + " It has been logged.", null);
    }
}
