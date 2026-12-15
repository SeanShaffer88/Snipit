namespace Snipit;

internal enum RecorderLane { MonitorMp4, MonitorGif, Scheduled, Interval, WindowGif }
internal enum RecorderPhase { Armed, Starting, CancelStarting, Active, Finishing }
internal enum RecorderRejection { None, Busy, ShuttingDown, NoExplicitWindow, UnavailableWindow }
internal enum RecorderStopAction { CancelArm, CancelStart, Finalize, Join }
internal enum RecorderOutcome { Cancelled, NoFrames, Failed, Saved }

internal readonly record struct WindowRecorderIdentity(nint Handle, uint ProcessId, uint ThreadId)
{
    internal bool IsValid => Handle != 0 && ProcessId != 0 && ThreadId != 0;
}

internal readonly record struct WindowRecorderObservation(
    WindowRecorderIdentity Identity, bool Visible, bool Minimized, bool Cloaked, bool IsSnipit, int Width, int Height)
{
    internal bool CanStart => Visible && !Minimized && !Cloaked && !IsSnipit &&
        Width is >= 16 and <= 960 && Height is >= 16 and <= 540;
}

internal readonly record struct RecorderResult(RecorderOutcome Outcome, string? SavedPath = null);

/// <summary>Pure shared ownership boundary for Recorder.</summary>
internal sealed class RecorderAdmission<TSession> where TSession : class
{
    internal sealed class Lease(RecorderLane lane, WindowRecorderIdentity? target, Task<RecorderResult> completion)
    {
        private readonly CancellationTokenSource _startup = new();
        internal CancellationToken StartupToken => _startup.Token;
        // CancelAsync marks the token immediately and runs native registrations
        // outside the admission lock. Forced shutdown must never wait for them.
        internal Task CancelStartupAsync() => _startup.CancelAsync();
        internal RecorderLane Lane { get; } = lane;
        internal WindowRecorderIdentity? Target { get; } = target;
        internal Task<RecorderResult> Completion { get; } = completion;
    }

    internal readonly record struct Reservation(Lease? Owner, RecorderRejection Rejection);
    internal readonly record struct StopPlan(RecorderStopAction Action, Lease Owner, TSession? Session);

    private readonly object _gate = new();
    private Lease? _current;
    private TaskCompletionSource<RecorderResult>? _completion;
    private RecorderPhase _phase;
    private TSession? _session;
    private Action? _discardPendingOutput;
    private bool _closed, _sessionEnding, _startInvoked;

    internal Lease? RunningOrStarting
    {
        get { lock (_gate) return _phase != RecorderPhase.Armed ? _current : null; }
    }

    internal bool ClaimStart(Lease owner)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_current, owner) || _startInvoked) return false;
            if (_closed || _phase != RecorderPhase.Starting) return false;
            _startInvoked = true;
            return true;
        }
    }

    internal bool CanAttach(Lease owner)
    {
        lock (_gate) return !_closed && ReferenceEquals(_current, owner) && _phase == RecorderPhase.Starting;
    }

    // Removing a schedule never commands an attached video to stop.
    internal void CancelPending(Lease owner)
    {
        lock (_gate)
            if (ReferenceEquals(_current, owner) && _phase is RecorderPhase.Armed or RecorderPhase.Starting)
                StopLocked(owner);
    }

    internal void TrackPendingOutput(Lease owner, Action discard)
    {
        lock (_gate)
        {
            if (!_closed && ReferenceEquals(_current, owner) && _phase == RecorderPhase.Starting)
            {
                _discardPendingOutput = discard;
                return;
            }
        }
        discard(); // The reservation closed while the backend allocated its scratch file.
    }

    // Teardown can end the process before the native cancellation callback runs.
    // Mark any unattached output for deletion while the file handle still exists.
    internal void SetSessionEnding(bool ending)
    {
        if (ending) InterruptPending(permanent: false);
        else lock (_gate) _sessionEnding = false;
    }

    internal void SealExternalShutdown() => InterruptPending(permanent: true);

    private void InterruptPending(bool permanent)
    {
        Action? discard;
        lock (_gate)
        {
            if (permanent) _closed = true;
            else _sessionEnding = true;
            discard = _discardPendingOutput;
            _discardPendingOutput = null;
            if (_current is { } owner && _phase is RecorderPhase.Armed or RecorderPhase.Starting)
                StopLocked(owner);
        }
        discard?.Invoke();
    }

    internal Reservation ReserveExisting(RecorderLane lane)
    {
        if (lane is not (RecorderLane.MonitorMp4 or RecorderLane.MonitorGif or RecorderLane.Scheduled or RecorderLane.Interval))
            throw new ArgumentOutOfRangeException(nameof(lane), "Window capture must carry an explicit target.");
        lock (_gate) return Reserve(lane, null);
    }

    internal Reservation ReserveWindow(WindowRecorderIdentity? chosen, WindowRecorderObservation? observed)
    {
        if (chosen is not { IsValid: true } target) return new(null, RecorderRejection.NoExplicitWindow);
        if (observed is not { CanStart: true } live || live.Identity != target)
            return new(null, RecorderRejection.UnavailableWindow);
        lock (_gate) return Reserve(RecorderLane.WindowGif, target);
    }

    private Reservation Reserve(RecorderLane lane, WindowRecorderIdentity? target)
    {
        if (_closed || _sessionEnding) return new(null, RecorderRejection.ShuttingDown);
        if (_current is not null) return new(null, RecorderRejection.Busy);
        _phase = lane == RecorderLane.Scheduled ? RecorderPhase.Armed : RecorderPhase.Starting;
        _startInvoked = false;
        _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _current = new Lease(lane, target, _completion.Task);
        return new(_current, RecorderRejection.None);
    }

    // The timer carries its original lease. Disarm and start never open a gap for another lane.
    internal bool TryBeginScheduled(Lease owner)
    {
        lock (_gate)
        {
            if (_closed || !ReferenceEquals(_current, owner) || _phase != RecorderPhase.Armed) return false;
            _phase = RecorderPhase.Starting;
            return true;
        }
    }

    // A cancelled or stale async start cannot register a session. Its creator still owns disposal
    // and must call Finish after cleanup; do not transfer its result or release the lease early.
    internal bool TryAttach(Lease owner, TSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (_gate)
        {
            if (_closed || !_startInvoked || !ReferenceEquals(_current, owner) || _phase != RecorderPhase.Starting) return false;
            _discardPendingOutput = null; // Attached output is owned by the normal stop/finalize path.
            _phase = RecorderPhase.Active;
            _session = session;
            return true;
        }
    }

    // Every limit/close/timer callback must carry its own lease, not merely stop the latest session.
    internal StopPlan? Stop(Lease owner)
    {
        lock (_gate) return StopLocked(owner);
    }

    internal StopPlan? BeginShutdown()
    {
        lock (_gate)
        {
            _closed = true;
            return _current is { } owner ? StopLocked(owner) : null;
        }
    }

    private StopPlan? StopLocked(Lease owner)
    {
        if (!ReferenceEquals(_current, owner)) return null;
        switch (_phase)
        {
            case RecorderPhase.Armed:
                CompleteLocked(new(RecorderOutcome.Cancelled));
                return new(RecorderStopAction.CancelArm, owner, null);
            case RecorderPhase.Starting:
                if (_startInvoked)
                {
                    _phase = RecorderPhase.CancelStarting;
                    _ = owner.CancelStartupAsync();
                }
                else CompleteLocked(new(RecorderOutcome.Cancelled));
                return new(RecorderStopAction.CancelStart, owner, null);
            case RecorderPhase.Active:
                _phase = RecorderPhase.Finishing;
                return new(RecorderStopAction.Finalize, owner, _session);
            default:
                return new(RecorderStopAction.Join, owner, null);
        }
    }

    // Called only after the start owner has discarded its resource or the single finalizer has
    // cleaned up and optionally committed the output. The I/O adapter, not this gate, verifies bytes.
    internal bool Finish(Lease owner, RecorderResult result)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_current, owner)) return false;
            if (_phase is not (RecorderPhase.Starting or RecorderPhase.CancelStarting or RecorderPhase.Finishing)) return false;
            if (_phase == RecorderPhase.CancelStarting && result.Outcome is not (RecorderOutcome.Cancelled or RecorderOutcome.Failed)) return false;
            if (result.Outcome == RecorderOutcome.Saved)
            {
                if (_phase != RecorderPhase.Finishing || string.IsNullOrWhiteSpace(result.SavedPath)) return false;
                if (owner.Lane == RecorderLane.WindowGif &&
                    !string.Equals(Path.GetExtension(result.SavedPath), ".gif", StringComparison.OrdinalIgnoreCase)) return false;
            }
            else if (!Enum.IsDefined(result.Outcome) || result.SavedPath is not null) return false;
            CompleteLocked(result);
            return true;
        }
    }

    private void CompleteLocked(RecorderResult result)
    {
        var completion = _completion!;
        _discardPendingOutput = null;
        _session = null;
        _current = null;
        _completion = null;
        completion.SetResult(result);
    }
}
