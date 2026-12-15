using Snipit;
using Lease = Snipit.RecorderAdmission<RecorderHostReplay.Session>.Lease;

internal static class RecorderHostReplay
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(3);

    internal sealed class Session { public int Disposed; }

    private static TaskCompletionSource<T> Gate<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static void Need(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
    private static Task<bool> Host(Func<bool> operation) => Task.FromResult(operation());
    private static Task Discard(Session session) { Interlocked.Increment(ref session.Disposed); return Task.CompletedTask; }

    internal static async Task RunAsync()
    {
        var bridge = new RecorderHostBridge<Session>();
        var armed = bridge.ArmSchedule()!;
        Need(bridge.RunningOrStarting is null && bridge.ReserveManual(false) is null,
            "An armed pilot timer reserves video, but Stop Video cannot cancel it.");
        bridge.CancelSchedule(armed);
        Need((await armed.Completion.WaitAsync(Budget)).Outcome == RecorderOutcome.Cancelled,
            "Cancel disarms only its reservation.");

        var exiting = new RecorderHostBridge<Session>();
        var unclaimed = exiting.ReserveManual(true)!;
        var exit = await exiting.ShutdownAsync(_ => throw new InvalidOperationException("Nothing to finalize."))
            .WaitAsync(Budget);
        Need(exit?.Result.Outcome == RecorderOutcome.Cancelled && unclaimed.Completion.IsCompletedSuccessfully,
            "Exit must finish even if the dispatcher never invokes an unclaimed factory.");
        var staleStart = await exiting.StartAsync(unclaimed, () => throw new InvalidOperationException("Stale start."),
            Host, (_, _) => { }, Discard);
        Need(staleStart.Cancelled, "A delayed start cannot reopen a closed host.");

        var cancelledBeforeFactory = bridge.ArmSchedule()!;
        Need(bridge.BeginSchedule(cancelledBeforeFactory), "Synthetic schedule must promote before being cancelled.");
        bridge.CancelSchedule(cancelledBeforeFactory);
        var notOpened = await bridge.StartAsync(cancelledBeforeFactory,
            () => throw new InvalidOperationException("A cancelled ticket must not invoke a new backend."),
            Host, (_, _) => { }, Discard).WaitAsync(Budget);
        Need(notOpened.Cancelled
            && (await cancelledBeforeFactory.Completion.WaitAsync(Budget)).Outcome == RecorderOutcome.Cancelled,
            "Cancellation before a factory ever runs releases without waiting for a nonexistent resource.");

        var noEncoder = bridge.ReserveManual(true)!;
        var failedStart = await bridge.StartAsync(noEncoder, () => Task.FromResult<Session?>(null),
            Host, (_, _) => throw new InvalidOperationException("No session can bind."), Discard).WaitAsync(Budget);
        Need(!failedStart.Attached && !failedStart.Cancelled
            && (await noEncoder.Completion.WaitAsync(Budget)).Outcome == RecorderOutcome.Failed,
            "Ordinary unavailable-encoder failure completes without leaving an admission behind.");

        var starting = bridge.ReserveManual(false)!;
        var backend = Gate<Session?>();
        var disposalEntered = Gate<bool>();
        var disposalMayReturn = Gate<bool>();
        var late = new Session();
        int bound = 0, accidentalFactory = 0;
        Task<RecorderResult> UnexpectedFinalizer(Session _) => throw new InvalidOperationException("Never finalize a pending or stale session.");
        Task<RecorderHostBridge<Session>.StartResult> start = bridge.StartAsync(starting, () => backend.Task, Host,
            (_, _) => Interlocked.Increment(ref bound),
            async session =>
            {
                disposalEntered.TrySetResult(true);
                await disposalMayReturn.Task;
                await Discard(session);
            });
        var duplicate = await bridge.StartAsync(starting, () =>
        {
            Interlocked.Increment(ref accidentalFactory);
            return Task.FromResult<Session?>(new Session());
        }, Host, (_, _) => { }, Discard).WaitAsync(Budget);
        Need(!duplicate.Attached && accidentalFactory == 0, "One start ticket invokes only one backend.");
        var stopStarting = bridge.StopAsync(starting, UnexpectedFinalizer);
        backend.SetResult(late);
        await disposalEntered.Task.WaitAsync(Budget);
        Need(bridge.ReserveManual(true) is null && !stopStarting.IsCompleted && bound == 0,
            "A late backend result cannot bind, save, or release admission while discarding.");
        disposalMayReturn.SetResult(true);
        Need((await start.WaitAsync(Budget)).Cancelled && late.Disposed == 1
            && (await stopStarting.WaitAsync(Budget))?.Result.Outcome == RecorderOutcome.Cancelled,
            "The pending Stop finishes only after the precise late resource was disposed.");

        var scheduled = bridge.ArmSchedule()!;
        Need(!bridge.BeginSchedule(armed) && bridge.BeginSchedule(scheduled) && !bridge.BeginSchedule(scheduled),
            "An old timer is rejected; the current timer promotes its original lease just once.");
        var scheduledSession = new Session();
        var uiReady = Gate<Func<bool>>();
        var uiReturn = Gate<bool>();
        Lease? boundOwner = null;
        var scheduledStart = bridge.StartAsync(scheduled, () => Task.FromResult<Session?>(scheduledSession),
            callback => { uiReady.SetResult(callback); return uiReturn.Task; },
            (_, lease) => boundOwner = lease, Discard);
        var uiAttach = await uiReady.Task.WaitAsync(Budget);
        Need(bridge.ReserveManual(false) is null && !scheduledStart.IsCompleted && boundOwner is null,
            "Before the host callback runs, there is no published session or second admission.");
        uiReturn.SetResult(uiAttach());
        Need((await scheduledStart.WaitAsync(Budget)).Attached && ReferenceEquals(boundOwner, scheduled),
            "The real bridge binds only on the host dispatcher adapter and keeps the schedule identity.");
        bridge.CancelSchedule(scheduled);
        Need(ReferenceEquals(bridge.RunningOrStarting, scheduled) && !scheduled.Completion.IsCompleted,
            "Cancelling an already started schedule does not stop its video.");

        async Task<RecorderResult> FinishScheduled(Session session)
        {
            Need(ReferenceEquals(session, scheduledSession), "The deadline must carry the scheduled session.");
            await Discard(session);
            return new(RecorderOutcome.Saved, "scheduled.mp4");
        }
        Need((await bridge.StopAsync(scheduled, FinishScheduled).WaitAsync(Budget))?.Result.SavedPath == "scheduled.mp4",
            "The scheduled deadline saves exactly its own attached session.");

        var manual = bridge.ReserveManual(true)!;
        var active = new Session();
        Need((await bridge.StartAsync(manual, () => Task.FromResult<Session?>(active), Host, (_, _) => { }, Discard)
                .WaitAsync(Budget)).Attached,
            "Manual GIF can start after the previous recording's terminal cleanup.");
        Need(await bridge.StopAsync(scheduled, UnexpectedFinalizer).WaitAsync(Budget) is null
            && await bridge.StopAsync(starting, UnexpectedFinalizer).WaitAsync(Budget) is null,
            "A stale scheduled deadline or previously captured limit cannot touch the new video.");
        int finishes = 0;
        var releaseFinish = Gate<bool>();
        async Task<RecorderResult> FinishOnce(Session session)
        {
            Need(ReferenceEquals(session, active), "Only the new exact attached session may be finalized.");
            Interlocked.Increment(ref finishes);
            await releaseFinish.Task;
            await Discard(session);
            return new(RecorderOutcome.Saved, "manual.gif");
        }
        var limit = bridge.StopAsync(manual, FinishOnce);
        var userStop = bridge.StopAsync(manual, UnexpectedFinalizer);
        var trayExit = bridge.ShutdownAsync(UnexpectedFinalizer);
        Need(finishes == 1 && bridge.ReserveManual(false) is null && !trayExit.IsCompleted,
            "Limit, manual Stop and explicit Exit share one finalizer and keep the lease until cleanup.");
        releaseFinish.SetResult(true);
        Need((await limit.WaitAsync(Budget))?.Action == RecorderStopAction.Finalize
            && (await userStop.WaitAsync(Budget))?.Action == RecorderStopAction.Join
            && (await trayExit.WaitAsync(Budget))?.Result.SavedPath == "manual.gif"
            && active.Disposed == 1 && bridge.ReserveManual(false) is null,
            "Joiners see one result, and Exit permanently closes video admission on this host.");

        var forced = new RecorderHostBridge<Session>();
        var forcedOwner = forced.ReserveManual(false)!;
        var forcedSession = new Session();
        var dispatched = Gate<Func<bool>>();
        var dispatcherClosed = Gate<bool>();
        var forcedStart = forced.StartAsync(forcedOwner, () => Task.FromResult<Session?>(forcedSession),
            callback => { dispatched.SetResult(callback); return dispatcherClosed.Task; },
            (_, _) => throw new InvalidOperationException("No native session may attach after shutdown."), Discard);
        var delayedAttach = await dispatched.Task.WaitAsync(Budget);
        forced.SealExternalShutdown(); // no dispatcher or backend wait in forced shutdown
        Need(!forcedStart.IsCompleted && !delayedAttach(), "Sealing is non-blocking and invalidates a queued host attach.");
        dispatcherClosed.SetCanceled(); // WPF dispatcher no longer has a live queue
        Need((await forcedStart.WaitAsync(Budget)).Cancelled && forcedSession.Disposed == 1
            && forced.ReserveManual(false) is null && forcedOwner.Completion.IsCompleted,
            "Discard and terminal completion do not need to post to a dead dispatcher after backend creation.");

        var pendingFiles = new RecorderHostBridge<Session>();
        var pendingOwner = pendingFiles.ReserveManual(false)!;
        int abandoned = 0;
        pendingFiles.TrackPendingOutput(pendingOwner, () => abandoned++);
        pendingFiles.SealExternalShutdown();
        pendingFiles.SealExternalShutdown();
        Need(abandoned == 1, "Forced shutdown discards a pending output once, before it returns.");
        pendingFiles.TrackPendingOutput(pendingOwner, () => abandoned++);
        Need(abandoned == 2, "A late allocation after shutdown must immediately discard its own output.");

        foreach (bool completed in new[] { false, true })
        {
            var query = new RecorderHostBridge<Session>();
            var provisional = query.ReserveManual(false)!;
            int discarded = 0;
            query.TrackPendingOutput(provisional, () => discarded++);
            query.SetSessionEnding(true);
            query.SetSessionEnding(true);
            Need(discarded == 1 && query.ReserveManual(true) is null, "Query releases pending output and pauses admission.");
            if (completed) query.SealExternalShutdown();
            query.SetSessionEnding(false);
            Need((query.ReserveManual(false) is null) == completed, "Only canceled logoff resumes admission.");
        }

        var attachedFiles = new RecorderHostBridge<Session>();
        var attachedOwner = attachedFiles.ReserveManual(false)!;
        var attached = await attachedFiles.StartAsync(attachedOwner, () =>
        {
            attachedFiles.TrackPendingOutput(attachedOwner, () => abandoned++);
            return Task.FromResult<Session?>(new Session());
        }, Host, (_, _) => { }, Discard);
        attachedFiles.SetSessionEnding(true);
        attachedFiles.SetSessionEnding(false);
        attachedFiles.SealExternalShutdown();
        Need(attached.Attached && abandoned == 2, "Forced shutdown preserves the active finalizer's output.");

        var preparing = new RecorderHostBridge<Session>();
        var preparingOwner = preparing.ReserveManual(false)!;
        var cleanup = Gate<bool>();
        var cancelled = Gate<bool>();
        async Task<Session?> PrepareEncoder()
        {
            try { await Task.Delay(Timeout.Infinite, preparingOwner.StartupToken); }
            finally { cancelled.SetResult(true); await cleanup.Task; }
            throw new InvalidOperationException("A cancelled preparation cannot produce a session.");
        }
        var pending = preparing.StartAsync(preparingOwner, PrepareEncoder, Host, (_, _) => { }, Discard);
        var shutdown = preparing.ShutdownAsync(UnexpectedFinalizer);
        await cancelled.Task.WaitAsync(Budget);
        Need(!shutdown.IsCompleted, "Exit must wait for cancelled encoder preparation to release its resources.");
        cleanup.SetResult(true);
        Need((await pending.WaitAsync(Budget)).Cancelled &&
            (await shutdown.WaitAsync(Budget))?.Result.Outcome == RecorderOutcome.Cancelled,
            "Pending preparation observes shutdown without returning a native session.");

        var blocked = new RecorderHostBridge<Session>();
        var blockedOwner = blocked.ReserveManual(true)!;
        var blockedBackend = Gate<Session?>();
        var blockedStart = blocked.StartAsync(blockedOwner, () => blockedBackend.Task, Host, (_, _) => { },
            _ => throw new IOException("Synthetic late teardown failure."));
        _ = blocked.StopAsync(blockedOwner, UnexpectedFinalizer);
        blockedBackend.SetResult(new Session());
        try { await blockedStart.WaitAsync(Budget); throw new InvalidOperationException("A failed discard must fail."); }
        catch (IOException) { }
        Need(blocked.ReserveManual(false) is null && (await blockedOwner.Completion.WaitAsync(Budget)).Outcome == RecorderOutcome.Failed,
            "Do not admit another capture after unconfirmed resource teardown.");

        Console.WriteLine("Recorder host bridge: manual, schedule, stale callbacks, late cancellation, single finalizer, explicit Exit, and forced detach passed. No capture initialized.");
    }
}
