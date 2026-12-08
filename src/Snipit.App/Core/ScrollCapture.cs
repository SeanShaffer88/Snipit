using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>
/// Scrolling capture (roadmap Phase 3): capture an element's full scrollable
/// content as one tall image. Strategy, in order:
/// 1. UIA ScrollPattern — read the view size, jump to planned offsets
///    (<see cref="ScrollStitch.Plan"/>), capture each viewport, compose exactly.
/// 2. Wheel fallback — scroll with synthetic wheel ticks and stitch strips by
///    their measured overlap (<see cref="ScrollStitch.FindOverlap"/>), stopping
///    when a strip adds no new rows.
/// All UIA calls run on the UIA worker thread; captures run on the UI thread
/// after the overlays have hidden. Bounded: at most 40 strips / 32,767 px tall.
/// </summary>
internal static class ScrollCapture
{
    private const int MaxStrips = 40;
    private const int MaxHeight = 32767;
    private const int SettleMs = 300;

    public static async Task<CaptureResult> CaptureAsync(AutomationElement element, RectPx viewport,
        UiaWorker uia, IReadOnlyList<MonitorInfo> monitors, uint matteArgb, CancellationToken ct)
    {
        var probe = await RunUia(uia, () => Probe(element), ct);
        if (probe is { ViewSizePercent: > 0 and < 99.9 } p)
            return await PatternCaptureAsync(p, viewport, uia, monitors, matteArgb, ct);
        return await WheelCaptureAsync(element, viewport, uia, monitors, matteArgb, ct);
    }

    /// <summary>
    /// Runs one UIA step on the worker thread, ending with the capture's cancellation instead of
    /// the worker's own: a stop (Esc, Print Screen again, the watchdog) must abandon a scrolling
    /// capture the same way it abandons any other session, not surface as a failed task.
    /// </summary>
    private static async Task<T> RunUia<T>(UiaWorker uia, Func<T> work, CancellationToken ct)
    {
        var task = uia.RunAsync(work);
        try { return await task.WaitAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
    }

    private sealed record ProbeResult(AutomationElement Scrollable, double ViewSizePercent, double ScrollPercent);

    /// <summary>Find the nearest scrollable element (self or an ancestor) and its view metrics. UIA thread only.</summary>
    private static ProbeResult? Probe(AutomationElement element)
    {
        var walker = TreeWalker.ControlViewWalker;
        var el = element;
        for (int i = 0; i < 8 && el is not null; i++)
        {
            try
            {
                if (el.TryGetCurrentPattern(ScrollPattern.Pattern, out object pat) && pat is ScrollPattern sp
                    && sp.Current.VerticallyScrollable && sp.Current.VerticalViewSize > 0)
                    return new ProbeResult(el, sp.Current.VerticalViewSize, sp.Current.VerticalScrollPercent);
            }
            catch (ElementNotAvailableException) { return null; }
            el = walker.GetParent(el);
        }
        return null;
    }

    private static async Task<CaptureResult> PatternCaptureAsync(ProbeResult probe, RectPx viewport,
        UiaWorker uia, IReadOnlyList<MonitorInfo> monitors, uint matteArgb, CancellationToken ct)
    {
        int contentHeight = Math.Min(MaxHeight, (int)Math.Round(viewport.Height * 100.0 / probe.ViewSizePercent));
        int[] offsets = ScrollStitch.Plan(viewport.Height, contentHeight, 48);
        var strips = new List<ScrollStrip>(offsets.Length);
        try
        {
            foreach (int offset in offsets)
            {
                ct.ThrowIfCancellationRequested();
                double percent = contentHeight <= viewport.Height ? 0 : offset * 100.0 / (contentHeight - viewport.Height);
                await RunUia(uia, () => { SetScroll(probe.Scrollable, percent); return true; }, ct);
                await Task.Delay(SettleMs, ct);
                var shot = CaptureEngine.Capture(viewport, monitors, matteArgb);
                strips.Add(new ScrollStrip(offset, viewport.Height, PixelsOf(shot.Image)));
            }
        }
        finally
        {
            // Leave the target scrolled the way we found it.
            try { await uia.RunAsync(() => { SetScroll(probe.Scrollable, probe.ScrollPercent); return true; }).WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or TimeoutException or OperationCanceledException)
            { Log.Debug("Scrolling capture could not restore the scroll position: " + ex.Message); }
        }
        byte[] composed = ScrollStitch.Compose(viewport.Width, contentHeight, strips);
        return ToResult(composed, viewport, contentHeight);
    }

    private static void SetScroll(AutomationElement el, double percent)
    {
        if (el.TryGetCurrentPattern(ScrollPattern.Pattern, out object pat) && pat is ScrollPattern sp)
            sp.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, percent);
    }

    private static async Task<CaptureResult> WheelCaptureAsync(AutomationElement element, RectPx viewport,
        UiaWorker uia, IReadOnlyList<MonitorInfo> monitors, uint matteArgb, CancellationToken ct)
    {
        try { await RunUia(uia, () => { try { element.SetFocus(); } catch (ElementNotAvailableException) { } return true; }, ct); }
        catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException) { }

        var first = CaptureEngine.Capture(viewport, monitors, matteArgb);
        // Growable accumulation (RESOURCE-REVIEW §3.2): the buffer's capacity is
        // separate from its used rows, so appending a strip no longer re-copies the
        // whole accumulated image. MaxHeight clamps the used rows, never capacity.
        var acc = new ScrollBuffer(viewport.Width, PixelsOf(first.Image), viewport.Height);
        int cx = viewport.X + viewport.Width / 2, cy = viewport.Y + viewport.Height / 2;

        // The wheel needs the pointer over the target, so the pointer is parked in the middle of
        // the view for the whole run. Put it back where the user left it afterwards — on every
        // way out, including a cancelled or failed capture — so the session leaves no trace.
        var (homeX, homeY) = MonitorEnumerator.CursorPos();
        try
        {
            for (int i = 1; i < MaxStrips && acc.Height < MaxHeight; i++)
            {
                ct.ThrowIfCancellationRequested();
                NativeMethods.SetCursorPos(cx, cy);
                NativeMethods.Wheel(-5);
                await Task.Delay(SettleMs, ct);
                var shot = CaptureEngine.Capture(viewport, monitors, matteArgb);
                byte[] strip = PixelsOf(shot.Image);
                int overlap = ScrollStitch.FindOverlap(acc.UsedPixels, acc.Height, strip, viewport.Height, viewport.Width);
                int newRows = viewport.Height - overlap;
                if (newRows <= 0) break; // the view stopped moving: end of content
                int take = Math.Min(newRows, MaxHeight - acc.Height);
                acc.Append(strip, overlap, take);
            }
        }
        finally
        {
            NativeMethods.SetCursorPos(homeX, homeY);
        }
        return ToResult(acc.ToArray(), viewport, acc.Height);
    }

    private static byte[] PixelsOf(BitmapSource image)
    {
        var fmt = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[fmt.PixelWidth * fmt.PixelHeight * 4];
        fmt.CopyPixels(bytes, fmt.PixelWidth * 4, 0);
        return bytes;
    }

    private static CaptureResult ToResult(byte[] bgra, RectPx viewport, int height)
    {
        var bmp = BitmapSource.Create(viewport.Width, height, 96, 96, PixelFormats.Bgra32, null, bgra, viewport.Width * 4);
        bmp.Freeze();
        var rect = new RectPx(viewport.X, viewport.Y, viewport.Width, height);
        return new CaptureResult(bmp, rect, false, rect.Area / 1_000_000.0, 1);
    }
}
