using Snipit.Core;
using Owner = Snipit.Core.RecordingStartGate.Owner;

namespace Snipit.SelfTest;

internal static partial class Tests
{
    public static void RecordingStartOwnership() => RecordingStartOwnershipAsync().GetAwaiter().GetResult();

    // Pure gate and delayed fake backend only: no AppHost, WGC, audio,
    // real screen, preference file or output is involved.
    private static async Task RecordingStartOwnershipAsync()
    {
        var gate=new RecordingStartGate();
        var first=gate.TryBegin(Owner.Manual) ?? throw new Exception("initial reservation unavailable");
        Check(gate.Pending && !gate.Cancelling && !gate.Poisoned,"initial reservation");
        Check(gate.TryBegin(Owner.Scheduled)==null,"scheduled cannot overlap delayed manual start");
        Check(gate.TryBegin(Owner.Manual)==null,"reopened window cannot overlap");
        Check(gate.Cancel(Owner.Scheduled)==null && gate.CanPublish(first),"cancel schedule cannot cancel manual start");
        Check(gate.Cancel(Owner.Manual)==first && first.Token.IsCancellationRequested && gate.Cancelling,"manual cancel");
        Check(!gate.CanPublish(first) && !first.Cleaned.IsCompleted,"cancel does not release backend reservation");
        Check(gate.TryBegin(Owner.Manual)==null && gate.TryBegin(Owner.Scheduled)==null,"no overlapping cleanup");
        gate.Finish(first,true);
        Check(!gate.Pending && first.Cleaned.IsCompletedSuccessfully,"confirmed cleanup releases");
        var next=gate.TryBegin(Owner.Scheduled) ?? throw new Exception("second reservation unavailable");
        Check(!gate.Cancelling && gate.CanPublish(next),"fresh operation");
        gate.Finish(first,false);
        Check(gate.Pending && !gate.Poisoned && gate.CanPublish(next),"stale completion cannot release or poison newer attempt");
        Check(gate.Cancel(Owner.Manual)==null,"closing manual window cannot disarm explicitly scheduled start");
        Check(gate.Cancel()==next && !gate.CanPublish(next),"global Stop cancels pending scheduled owner");
        gate.Finish(next,false);
        Check(gate.Poisoned && !gate.Pending && next.Cleaned.IsCompletedSuccessfully,"unconfirmed cleanup fails closed");
        Check(gate.TryBegin(Owner.Manual)==null && gate.TryBegin(Owner.Scheduled)==null,"poisoned gate refuses further capture");

        // Pure delayed backend simulation. The API itself is production candidate
        // source; this does not instantiate AppHost, WinRT, WGC or an actual recorder.
        var simulated=new RecordingStartGate();
        var ready=new TaskCompletionSource<FakeRecorder>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanup=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupStarted=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int starts=0, publish=0, discarded=0, workflow=0, prefWrites=0;
        FakeRecorder? running=null;
        async Task<bool> Start(Owner owner,Task<FakeRecorder> delayed,bool failCleanup=false)
        {
            var ticket=simulated.TryBegin(owner);
            if(ticket==null) return false;
            starts++;
            bool confirmed=true;
            try
            {
                var rec=await delayed;
                if(!simulated.CanPublish(ticket))
                {
                    discarded++;
                    cleanupStarted.TrySetResult();
                    await cleanup.Task;
                    confirmed=!failCleanup;
                    rec.Disposed=true;
                    return false;
                }
                running=rec;
                publish++; prefWrites++;
                return true;
            }
            finally {simulated.Finish(ticket,confirmed);}
        }
        var abandoned=Start(Owner.Scheduled,ready.Task);
        Check(starts==1 && simulated.Pending,"delayed backend invoked once");
        Check(!await Start(Owner.Manual,Task.FromResult(new FakeRecorder())) && starts==1,"manual warm overlap refused");
        var scheduled=simulated.Cancel(Owner.Scheduled)!;
        var late=new FakeRecorder();
        ready.SetResult(late);
        await cleanupStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Check(discarded==1 && simulated.Pending && !scheduled.Cleaned.IsCompleted,"delayed backend returned after cancellation, cleanup held");
        Check(!await Start(Owner.Manual,Task.FromResult(new FakeRecorder())),"start rejected during deferred cleanup");
        Check(running==null && publish==0 && workflow==0 && prefWrites==0,"abandoned attempt never owns output or preferences");
        cleanup.SetResult();
        Check(!await abandoned.WaitAsync(TimeSpan.FromSeconds(3)) && late.Disposed && scheduled.Cleaned.IsCompletedSuccessfully,"abandoned attempt discarded exactly once");
        Check(!simulated.Pending && !simulated.Poisoned,"cleanup confirmed");
        var accepted=new FakeRecorder();
        Check(await Start(Owner.Manual,Task.FromResult(accepted)) && running==accepted && publish==1 && prefWrites==1,"later ordinary start accepted");
        Check(!accepted.Disposed && !simulated.Pending && starts==2,"accepted output retained by host simulation");
    }

    private sealed class FakeRecorder { public bool Disposed; }
}
