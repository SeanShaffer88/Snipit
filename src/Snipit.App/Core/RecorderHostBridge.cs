namespace Snipit;

/// <summary>Shared runtime adapter for the normal video entry points and their offscreen test.</summary>
internal sealed class RecorderHostBridge<TSession> where TSession : class
{
    private readonly RecorderAdmission<TSession> _admission = new();

    internal readonly record struct StartResult(bool Attached, bool Cancelled);
    internal readonly record struct StopResult(RecorderStopAction Action, RecorderResult Result);

    internal RecorderAdmission<TSession>.Lease? RunningOrStarting => _admission.RunningOrStarting;

    internal RecorderAdmission<TSession>.Lease? ReserveManual(bool isGif) =>
        _admission.ReserveExisting(isGif ? RecorderLane.MonitorGif : RecorderLane.MonitorMp4).Owner;

    internal RecorderAdmission<TSession>.Lease? ReserveWindow(WindowRecorderIdentity chosen, WindowRecorderObservation? observed) =>
        _admission.ReserveWindow(chosen, observed).Owner;

    internal RecorderAdmission<TSession>.Lease? ArmSchedule() =>
        _admission.ReserveExisting(RecorderLane.Scheduled).Owner;

    internal bool BeginSchedule(RecorderAdmission<TSession>.Lease owner) => _admission.TryBeginScheduled(owner);
    internal void CancelSchedule(RecorderAdmission<TSession>.Lease owner) => _admission.CancelPending(owner);
    internal void TrackPendingOutput(RecorderAdmission<TSession>.Lease owner, Action discard) =>
        _admission.TrackPendingOutput(owner, discard);
    internal void SetSessionEnding(bool ending) => _admission.SetSessionEnding(ending);
    internal void SealExternalShutdown() => _admission.SealExternalShutdown();

    internal async Task<StartResult> StartAsync(RecorderAdmission<TSession>.Lease owner, Func<Task<TSession?>> create,
        Func<Func<bool>, Task<bool>> onHost, Action<TSession, RecorderAdmission<TSession>.Lease> bind,
        Func<TSession, Task> discard)
    {
        if (!_admission.ClaimStart(owner)) return new(false, true);

        TSession? session = null;
        bool attached = false, committed = false;
        RecorderOutcome result = RecorderOutcome.Failed;
        try
        {
            // Invoke on the caller's original context. After the backend
            // finishes, the owner can discard without a functioning UI.
            session = await create().ConfigureAwait(false);
            if (!_admission.CanAttach(owner))
            {
                result = RecorderOutcome.Cancelled;
                return new(false, true);
            }
            if (session is null) return new(false, false);
            committed = await onHost(() =>
            {
                if (!_admission.TryAttach(owner, session)) return false;
                attached = true;
                bind(session, owner); // bind and publish the active pointer on the dispatcher together
                return true;
            }).ConfigureAwait(false);
            if (!committed) result = RecorderOutcome.Cancelled;
            return new(committed, !committed);
        }
        catch (OperationCanceledException) when (!_admission.CanAttach(owner))
        {
            result = RecorderOutcome.Cancelled;
            return new(false, true);
        }
        finally
        {
            if (!committed)
            {
                // A binder that fails after attachment must still dispose that
                // exact session before releasing its admission.
                if (attached) _admission.Stop(owner);
                try { if (session is not null) await discard(session).ConfigureAwait(false); }
                catch
                {
                    _admission.SealExternalShutdown(); // cleanup is unconfirmed; do not admit another capture
                    result = RecorderOutcome.Failed;
                    throw;
                }
                finally { _admission.Finish(owner, new(result)); }
            }
        }
    }

    internal Task<StopResult?> StopAsync(RecorderAdmission<TSession>.Lease owner,
        Func<TSession, Task<RecorderResult>> finalize) => CompleteStopAsync(_admission.Stop(owner), finalize);

    internal Task<StopResult?> ShutdownAsync(Func<TSession, Task<RecorderResult>> finalize) =>
        CompleteStopAsync(_admission.BeginShutdown(), finalize);

    private async Task<StopResult?> CompleteStopAsync(RecorderAdmission<TSession>.StopPlan? plan,
        Func<TSession, Task<RecorderResult>> finalize)
    {
        if (plan is not { } action) return null;
        if (action.Action == RecorderStopAction.Finalize)
        {
            RecorderResult result = new(RecorderOutcome.Failed);
            try { result = await finalize(action.Session!).ConfigureAwait(false); }
            catch
            {
                _admission.SealExternalShutdown(); // teardown may not have completed
                throw;
            }
            finally
            {
                if (!_admission.Finish(action.Owner, result))
                    _admission.Finish(action.Owner, new(RecorderOutcome.Failed));
            }
        }
        return new StopResult(action.Action, await action.Owner.Completion.ConfigureAwait(false));
    }
}
