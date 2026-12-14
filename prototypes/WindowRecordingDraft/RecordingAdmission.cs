namespace Snipit.WindowRecordingDraft;

internal readonly record struct WindowIdentity(nint Handle, uint ProcessId, uint ThreadId)
{
    internal bool Valid => Handle != 0 && ProcessId != 0 && ThreadId != 0;
}

internal enum ExistingLane { MonitorOrRegion, Interval, Scheduled }
internal enum Rejection { None, Busy, NoWindow, StaleWindow, UnsupportedSize }

/// <summary>One lease across all lanes; the host must share this instance to make the guarantee real.</summary>
internal sealed class RecordingAdmission
{
    private readonly object _gate = new();
    private object? _holder;

    internal IDisposable? TryReserveExisting(ExistingLane lane)
    {
        lock (_gate)
        {
            if (_holder is not null || !Enum.IsDefined(lane)) return null;
            var lease = new Lease(this);
            _holder = lease;
            return lease;
        }
    }

    internal (WindowGifDraft? Clip, Rejection Rejection) TryStartWindow(WindowIdentity? chosen, WindowIdentity? observed,
        int width, int height, string path, ReadOnlySpan<byte> palette)
    {
        if (chosen is not { Valid: true } target) return (null, Rejection.NoWindow);
        if (observed != target) return (null, Rejection.StaleWindow);
        if (width is < 16 or > 960 || height is < 16 or > 540) return (null, Rejection.UnsupportedSize);
        lock (_gate)
        {
            if (_holder is not null) return (null, Rejection.Busy);
            var lease = new Lease(this);
            var clip = new WindowGifDraft(target, width, height, path, palette, lease);
            _holder = lease;
            return (clip, Rejection.None);
        }
    }

    private sealed class Lease(RecordingAdmission owner) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate)
                if (ReferenceEquals(owner._holder, this)) owner._holder = null;
        }
    }
}
