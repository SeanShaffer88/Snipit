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
    private const int SettleMs = 300;

    public static async Task<(CaptureResult Capture, string? Note)> CaptureAsync(AutomationElement element, RectPx viewport,
        UiaWorker uia, IReadOnlyList<MonitorInfo> monitors, uint matteArgb, CancellationToken ct)
    {
        var probe = await RunUia(uia, () => Probe(element), ct);
        if (probe is { ViewSizePercent: > 0 and < 99.9 } p)
        {
            // The selected child can be much smaller than the actual scrolling pane.
            // Capture the pane, never map its percentage to the picked child's height.
            if (p.Viewport.IsEmpty || VirtualDesktop.HasGaps(p.Viewport, monitors)
                || p.Viewport.Intersect(VirtualDesktop.Union(monitors)) != p.Viewport)
                throw new InvalidOperationException("The scrollable pane must be fully visible on screen.");
            var capture = await PatternCaptureAsync(p, p.Viewport, uia, monitors, matteArgb, ct);
            return (capture, p.Horizontal ? "Captured the current horizontal view only." : null);
        }
        var wheel = await WheelCaptureAsync(element, viewport, uia, monitors, matteArgb, ct);
        return (wheel, "Captured from the starting scroll position. The target does not report its full scroll range; check the result.");
    }

    /// <summary>
    /// Runs one UIA step on the worker thread, ending with the capture's cancellation instead of
    /// the worker's own: a stop (Esc, Print Screen again, the watchdog) must abandon a scrolling
    /// capture the same way it abandons any other session, not surface as a failed task.
    /// </summary>
    private static async Task<T> RunUia<T>(UiaWorker uia, Func<T> work, CancellationToken ct)
    {
        var task = uia.RunAsync(() => { ct.ThrowIfCancellationRequested(); return work(); });
        try { return await task.WaitAsync(TimeSpan.FromSeconds(3), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
    }

    private sealed record ProbeResult(AutomationElement Scrollable, double ViewSizePercent, double ScrollPercent,
        RectPx Bounds, RectPx Viewport, bool Horizontal, double HorizontalPercent);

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
                {
                    var current = sp.Current;
                    var bounds = el.Current.BoundingRectangle;
                    if (bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top)
                        || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom)) return null;
                    var fullPane = RectPx.FromLtrb((int)Math.Floor(bounds.Left), (int)Math.Floor(bounds.Top),
                        (int)Math.Ceiling(bounds.Right), (int)Math.Ceiling(bounds.Bottom));
                    var pane = fullPane;
                    foreach (AutomationElement bar in el.FindAll(TreeScope.Children,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ScrollBar)))
                    {
                        var r = bar.Current.BoundingRectangle;
                        if (bar.Current.IsOffscreen || r.IsEmpty || !double.IsFinite(r.Left)
                            || !double.IsFinite(r.Top) || !double.IsFinite(r.Right) || !double.IsFinite(r.Bottom)) continue;
                        var strip = RectPx.FromLtrb((int)Math.Floor(r.Left), (int)Math.Floor(r.Top),
                            (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom)).Intersect(pane);
                        if (strip.IsEmpty) continue;
                        // Only an edge-aligned narrow scrollbar spanning most of its axis.
                        if (strip.Height >= pane.Height * 0.8 && strip.Width <= 64)
                        {
                            if (strip.Right == pane.Right) pane = RectPx.FromLtrb(pane.X, pane.Y, strip.X, pane.Bottom);
                            else if (strip.X == pane.X) pane = RectPx.FromLtrb(strip.Right, pane.Y, pane.Right, pane.Bottom);
                        }
                        else if (strip.Width >= pane.Width * 0.8 && strip.Height <= 64 && strip.Bottom == pane.Bottom)
                            pane = RectPx.FromLtrb(pane.X, pane.Y, pane.Right, strip.Y);
                    }
                    return new ProbeResult(el, current.VerticalViewSize, current.VerticalScrollPercent, fullPane, pane,
                        current.HorizontallyScrollable, current.HorizontalScrollPercent);
                }
            }
            catch (ElementNotAvailableException) { return null; }
            el = walker.GetParent(el);
        }
        return null;
    }

    private static async Task<CaptureResult> PatternCaptureAsync(ProbeResult probe, RectPx viewport,
        UiaWorker uia, IReadOnlyList<MonitorInfo> monitors, uint matteArgb, CancellationToken ct)
    {
        if (!ScrollCapturePlan.TryPlan(viewport.Width, viewport.Height, probe.ViewSizePercent, out int contentHeight, out var offsets))
            throw new InvalidOperationException("The scrolling area is too large for one image. Select a smaller pane or use region capture.");

        ScrollBuffer? acc = null;
        int previousActual = 0;
        try
        {
            foreach (int offset in offsets)
            {
                ct.ThrowIfCancellationRequested();
                double percent = contentHeight <= viewport.Height ? 0 : offset * 100.0 / (contentHeight - viewport.Height);
                await RunUia(uia, () => { SetScroll(probe.Scrollable, percent); return true; }, ct);
                await Task.Delay(SettleMs, ct);
                double actual = await RunUia(uia, () => GetScrollPercent(probe), ct);
                if (!double.IsFinite(actual) || actual < 0 || actual > 100
                    || (offset == 0 && actual > 0.01) || (offset == offsets[^1] && actual < 99.99))
                    throw new InvalidOperationException("The target did not reach the required scroll position. No incomplete image was saved.");
                int actualOffset = (int)Math.Round(actual * (contentHeight - viewport.Height) / 100);
                var shot = await Task.Run(() => CaptureEngine.Capture(viewport, monitors, matteArgb), ct);
                ct.ThrowIfCancellationRequested();
                byte[] strip = PixelsOf(shot.Image);
                if (acc is null)
                    acc = new ScrollBuffer(viewport.Width, strip, viewport.Height);
                else
                {
                    // Check the actual visual seam and the provider's measured movement.
                    // A frozen, sticky, animated, or skipped strip is not a valid complete image.
                    if (!ScrollCapturePlan.TryVerifiedAdvance(acc.UsedPixels, acc.Height, strip,
                        viewport.Height, viewport.Width, actualOffset - previousActual, out int overlap)
                        || !ScrollCapturePlan.Fits(viewport.Width, acc.Height + viewport.Height - overlap))
                        throw new InvalidOperationException("Could not verify the scrolling image seam. No incomplete image was saved.");
                    acc.Append(strip, overlap, viewport.Height - overlap);
                }
                previousActual = actualOffset;
            }
            ct.ThrowIfCancellationRequested();
            if (acc is null || Math.Abs(acc.Height - contentHeight) > 2)
                throw new InvalidOperationException("Could not verify the full scrolling image height. No incomplete image was saved.");
            return ToResult(acc.ToArray(), viewport, acc.Height);
        }
        finally
        {
            // Leave the target scrolled the way we found it.
            try { await uia.RunAsync(() => { SetScroll(probe.Scrollable, probe.ScrollPercent); return true; }).WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or TimeoutException or OperationCanceledException)
            { Log.Debug("Scrolling capture could not restore the scroll position: " + ex.Message); }
        }
    }

    private static double GetScrollPercent(ProbeResult probe)
    {
        var el = probe.Scrollable;
        if (!el.TryGetCurrentPattern(ScrollPattern.Pattern, out object pat) || pat is not ScrollPattern sp)
            return double.NaN;
        var current = sp.Current;
        var r = el.Current.BoundingRectangle;
        if (el.Current.IsOffscreen || r.IsEmpty || !double.IsFinite(r.Left) || !double.IsFinite(r.Right)
            || !double.IsFinite(r.Top) || !double.IsFinite(r.Bottom)
            || RectPx.FromLtrb((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right),
                (int)Math.Ceiling(r.Bottom)) != probe.Bounds
            || Math.Abs(current.VerticalViewSize - probe.ViewSizePercent) > 0.05
            || Math.Abs(current.HorizontalScrollPercent - probe.HorizontalPercent) > 0.05)
            throw new InvalidOperationException("The scrolling pane moved or changed size during capture. No incomplete image was saved.");
        return current.VerticalScrollPercent;
    }

    private static void SetScroll(AutomationElement el, double percent)
    {
        if (el.TryGetCurrentPattern(ScrollPattern.Pattern, out object pat) && pat is ScrollPattern sp)
            sp.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, percent);
        else throw new InvalidOperationException("The scroll target is no longer available.");
    }

    private static async Task<CaptureResult> WheelCaptureAsync(AutomationElement element, RectPx viewport,
        UiaWorker uia, IReadOnlyList<MonitorInfo> monitors, uint matteArgb, CancellationToken ct)
    {
        try { await RunUia(uia, () => { try { element.SetFocus(); } catch (ElementNotAvailableException) { } return true; }, ct); }
        catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException) { }

        if (!ScrollCapturePlan.Fits(viewport.Width, viewport.Height))
            throw new InvalidOperationException("The scrolling area is too large for one image.");
        var first = await Task.Run(() => CaptureEngine.Capture(viewport, monitors, matteArgb), ct);
        ct.ThrowIfCancellationRequested();
        // Growable accumulation (RESOURCE-REVIEW §3.2): the buffer's capacity is
        // separate from its used rows, so appending a strip no longer re-copies the
        // whole accumulated image. The plan bounds used image rows before each append.
        var acc = new ScrollBuffer(viewport.Width, PixelsOf(first.Image), viewport.Height);
        int cx = viewport.X + viewport.Width / 2, cy = viewport.Y + viewport.Height / 2;

        // The wheel needs the pointer over the target, so the pointer is parked in the middle of
        // the view for the whole run. Put it back where the user left it afterwards — on every
        // way out, including a cancelled or failed capture — so the session leaves no trace.
        var (homeX, homeY) = MonitorEnumerator.CursorPos();
        try
        {
            for (int i = 1; i < ScrollCapturePlan.MaxStrips; i++)
            {
                ct.ThrowIfCancellationRequested();
                NativeMethods.SetCursorPos(cx, cy);
                NativeMethods.Wheel(-1);
                await Task.Delay(SettleMs, ct);
                var shot = await Task.Run(() => CaptureEngine.Capture(viewport, monitors, matteArgb), ct);
                ct.ThrowIfCancellationRequested();
                byte[] strip = PixelsOf(shot.Image);
                int overlap = ScrollStitch.FindOverlap(acc.UsedPixels, acc.Height, strip, viewport.Height, viewport.Width);
                if (overlap == viewport.Height)
                {
                    ct.ThrowIfCancellationRequested();
                    if (acc.Height == viewport.Height)
                        throw new InvalidOperationException("The target did not scroll. Use region capture instead.");
                    return ToResult(acc.ToArray(), viewport, acc.Height);
                }
                int newRows = viewport.Height - overlap;
                if (overlap < ScrollCapturePlan.MinimumOverlap)
                    throw new InvalidOperationException("Could not verify the scrolling image seam. No incomplete image was saved.");
                if (!ScrollCapturePlan.Fits(viewport.Width, acc.Height + newRows))
                    throw new InvalidOperationException("Scrolling capture exceeded the image limit. No incomplete image was saved.");
                acc.Append(strip, overlap, newRows);
            }
        }
        finally
        {
            NativeMethods.SetCursorPos(homeX, homeY);
        }
        throw new InvalidOperationException("Scrolling capture exceeded the strip limit before the target stopped scrolling. No incomplete image was saved.");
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
