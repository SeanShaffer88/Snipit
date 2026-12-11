using Snipit.Core;

namespace Snipit;

/// <summary>One interval (time-lapse) frame: capture a fixed target and write it to the run folder. No clipboard.</summary>
internal static class IntervalCapture
{
    public static async Task<string> CaptureOnceAsync(Preferences prefs, FullScreenTarget target, string folder, int index, CancellationToken token = default)
    {
        var cap = await CaptureBitmapAsync(prefs, target, token);
        return Exporter.Save(cap.Image, prefs, Path.Combine(folder, IntervalPlan.FrameName(index, prefs.Extension)));
    }

    /// <summary>Capture one frame without saving it (the animated-GIF sink writes frames itself).</summary>
    public static async Task<CaptureResult> CaptureBitmapAsync(Preferences prefs, FullScreenTarget target, CancellationToken token = default)
    {
        var monitors = MonitorEnumerator.Refresh();
        RectPx rect = VirtualDesktop.ResolveTarget(target, monitors, 0, 0)
                      ?? (monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0]).Bounds; // monitor vanished → primary
        return await PrepareFrameAsync(CaptureEngine.Capture(rect, monitors, prefs.MatteArgb), prefs, token);
    }

    internal static async Task<CaptureResult> PrepareFrameAsync(CaptureResult cap, Preferences prefs, CancellationToken token = default)
    {
        var (image, _, note) = await ModeRouter.ApplyCapturePostProcessAsync(cap.Image, prefs, allowTextClipboard: false);
        token.ThrowIfCancellationRequested();
        if (image is null) throw new InvalidOperationException(note);
        if (note is not null) Log.Info(note);
        return cap with { Image = image };
    }

    /// <summary>"Current monitor" is fixed once, when the run starts.</summary>
    public static FullScreenTarget ResolveStartTarget(FullScreenTarget t)
    {
        if (t.Kind != FullScreenKind.CurrentMonitor) return t;
        var (cx, cy) = MonitorEnumerator.CursorPos();
        var m = VirtualDesktop.MonitorAt(MonitorEnumerator.Current, cx, cy);
        return m is null ? t : FullScreenTarget.Monitor(m.Index);
    }
}
