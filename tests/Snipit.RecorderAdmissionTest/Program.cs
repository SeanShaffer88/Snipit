using Snipit;

static void Need(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }

var owner = new RecorderAdmission<object>();
var target = new WindowRecorderIdentity(42, 7, 9);
var live = new WindowRecorderObservation(target, true, false, false, false, 480, 270);
RecorderAdmission<object>.Lease Window() => owner.ReserveWindow(target, live).Owner
    ?? throw new InvalidOperationException("A valid explicit window could not reserve the recorder.");
RecorderAdmission<object>.Lease Existing(RecorderLane lane) => owner.ReserveExisting(lane).Owner
    ?? throw new InvalidOperationException("The expected existing lane could not reserve the recorder.");

Need(owner.ReserveWindow(null, live).Rejection == RecorderRejection.NoExplicitWindow, "Do not start from a suggested target alone.");
foreach (var mismatch in new[] { live with { Identity = target with { ThreadId = 8 } }, live with { Visible = false },
    live with { Minimized = true }, live with { Cloaked = true }, live with { IsSnipit = true }, live with { Width = 961 } })
    Need(owner.ReserveWindow(target, mismatch).Rejection == RecorderRejection.UnavailableWindow, "Invalid targets must not pick another source.");

try { owner.ReserveExisting(RecorderLane.WindowGif); throw new InvalidOperationException("Window mode accepted no selected target."); }
catch (ArgumentOutOfRangeException) { }

foreach (var lane in new[] { RecorderLane.MonitorMp4, RecorderLane.MonitorGif, RecorderLane.Interval })
{
    var start = Existing(lane);
    Need(owner.ReserveWindow(target, live).Rejection == RecorderRejection.Busy, "Pending existing start must exclude Window GIF.");
    Need(owner.ClaimStart(start), "The backend must claim the lease before opening resources.");
    using var lateResource = new MemoryStream(); // Start completed but has not replaced the provisional owner yet.
    Need(owner.Stop(start)?.Action == RecorderStopAction.CancelStart, "Cancel before attaching a newly created session.");
    Need(!owner.TryAttach(start, lateResource) && owner.ReserveExisting(RecorderLane.Scheduled).Rejection == RecorderRejection.Busy,
        "Late success cannot attach and its cleanup must keep the lease.");
    Need(owner.Stop(start)?.Action == RecorderStopAction.Join &&
        !owner.Finish(start, new(RecorderOutcome.Saved, "bad.mp4")) && !start.Completion.IsCompleted,
        "Startup cancellation cannot publish or release before cleanup.");
    lateResource.Dispose(); // Creator must free its resource before releasing admission.
    Need(owner.Finish(start, new(RecorderOutcome.Cancelled)) && (await start.Completion).Outcome == RecorderOutcome.Cancelled,
        "Allow new capture only after cancellation cleanup.");
}

var armed = Existing(RecorderLane.Scheduled);
Need(owner.ReserveWindow(target, live).Rejection == RecorderRejection.Busy, "An armed timer already owns the lane.");
Need(owner.Stop(armed)?.Action == RecorderStopAction.CancelArm && (await armed.Completion).Outcome == RecorderOutcome.Cancelled,
    "An unstarted schedule must cancel directly.");
var successor = Existing(RecorderLane.Scheduled);
Need(!owner.TryBeginScheduled(armed) && owner.Stop(armed) is null && !owner.Finish(armed, new(RecorderOutcome.Failed)),
    "An old timer cannot mention its replacement lease.");
Need(owner.TryBeginScheduled(successor) && !owner.TryBeginScheduled(successor) &&
    owner.ReserveWindow(target, live).Rejection == RecorderRejection.Busy,
    "A timer transfers the same reservation only once.");
var scheduledSession = new object();
Need(owner.ClaimStart(successor) && owner.TryAttach(successor, scheduledSession), "The scheduled lease did not attach.");
Need(owner.Stop(successor) is { Action: RecorderStopAction.Finalize, Session: var s } && ReferenceEquals(s, scheduledSession),
    "Stop must carry the exact session from its lease.");
Need(owner.Finish(successor, new(RecorderOutcome.NoFrames)), "A clean stop with no frames must release without a file.");

var window = Window();
Need(window.Target == target && window.Lane == RecorderLane.WindowGif &&
    owner.ReserveExisting(RecorderLane.MonitorMp4).Rejection == RecorderRejection.Busy,
    "One explicit window stays selected to the end.");
var actual = new object();
Need(owner.ClaimStart(window) && owner.TryAttach(window, actual) && !owner.Finish(window, new(RecorderOutcome.Saved, "early.gif")),
    "An active recorder cannot complete while it is still capturing.");
var stops = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(() => owner.Stop(window))));
var finalizer = stops.Single(plan => plan?.Action == RecorderStopAction.Finalize);
Need(ReferenceEquals(finalizer!.Value.Session, actual) && stops.Count(plan => plan?.Action == RecorderStopAction.Join) == 23,
    "Close/Stop/timeouts must all join the first finalizer.");
Need(owner.ReserveExisting(RecorderLane.Interval).Rejection == RecorderRejection.Busy &&
    !owner.Finish(window, new(RecorderOutcome.Saved, "wrong.mp4")) && !owner.Finish(window, new(RecorderOutcome.Failed, "other.gif")),
    "Do not free an active finalizer or claim its output under the wrong outcome or format.");
Need(owner.Finish(window, new(RecorderOutcome.Saved, "fixture.gif")) && (await window.Completion).SavedPath == "fixture.gif",
    "Only the finalizer returns the accepted output path.");
Need(!owner.Finish(window, new(RecorderOutcome.Failed)), "A previous outcome cannot be overwritten.");

var duringExit = Window(); // A fresh Start can immediately follow a completed Stop.
Need(owner.Stop(window) is null && owner.Stop(successor) is null && !duringExit.Completion.IsCompleted,
    "Late manual and scheduled stops must not affect the new owner.");
Need(owner.ClaimStart(duringExit) && owner.BeginShutdown()?.Action == RecorderStopAction.CancelStart && owner.BeginShutdown()?.Action == RecorderStopAction.Join,
    "Shutdown cancels a pending start at most once.");
Need(!owner.TryAttach(duringExit, new()) && owner.ReserveExisting(RecorderLane.MonitorGif).Rejection == RecorderRejection.ShuttingDown,
    "Shutdown must refuse new work while waiting for cleanup.");
Need(owner.Finish(duringExit, new(RecorderOutcome.Cancelled)) && owner.BeginShutdown() is null &&
    owner.ReserveWindow(target, live).Rejection == RecorderRejection.ShuttingDown,
    "Releasing the last owner does not reopen a shutting-down host.");

// The controller itself can release an active lease while an unrelated UI context is blocked.
// This is not a claim that native encoder teardown or the current AppHost is dispatcher-independent.
var shutdown = new RecorderAdmission<object>();
var active = shutdown.ReserveExisting(RecorderLane.MonitorMp4).Owner!;
Need(shutdown.ClaimStart(active) && shutdown.TryAttach(active, new()), "Shutdown test needs an active session.");
var context = SynchronizationContext.Current;
SynchronizationContext.SetSynchronizationContext(new NoDispatcher());
try
{
    Need(shutdown.BeginShutdown()?.Action == RecorderStopAction.Finalize, "Shutdown owns active teardown once.");
    _ = Task.Run(() => shutdown.Finish(active, new(RecorderOutcome.NoFrames)));
    Need(active.Completion.Wait(TimeSpan.FromSeconds(3)) && active.Completion.Result.Outcome == RecorderOutcome.NoFrames,
        "The pure admission completion must not require an available UI dispatcher.");
}
finally { SynchronizationContext.SetSynchronizationContext(context); }

Console.WriteLine("Recorder admission: explicit target, shared lanes, schedule transfer, late start, Stop race, and shutdown passed. No capture initialized.");

await RecorderHostReplay.RunAsync();

sealed class NoDispatcher : SynchronizationContext
{
    public override void Post(SendOrPostCallback callback, object? state) =>
        throw new InvalidOperationException("The pure recorder admission test must not post to a UI dispatcher.");
    public override void Send(SendOrPostCallback callback, object? state) =>
        throw new InvalidOperationException("The pure recorder admission test must not invoke a UI dispatcher.");
}
