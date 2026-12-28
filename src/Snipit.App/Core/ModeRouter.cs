using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>Drives one capture session through the state machine (§1): pick → delay → capture → bake, clipboard + file.</summary>
internal sealed class ModeRouter
{
    private readonly AppStateMachine _sm = new();
    private readonly UiaWorker _uia;
    private readonly Action<string, string, string?> _notify;
    private readonly Action _persistPrefs;
    private readonly Func<CaptureHotkey?>? _ownedCaptureHotkey;

    public ModeRouter(Preferences prefs, UiaWorker uia, Action<string, string, string?> notify, Action persistPrefs, Func<CaptureHotkey?>? ownedCaptureHotkey = null)
    {
        Prefs = prefs; _uia = uia; _notify = notify; _persistPrefs = persistPrefs;
        _ownedCaptureHotkey = ownedCaptureHotkey;
        if (prefs.LastCaptureRect is { Length: 4 } r) LastRect = new RectPx(r[0], r[1], r[2], r[3]);
    }

    public Preferences Prefs { get; set; }
    public bool IsBusy => _sm.State != AppState.Idle;

    /// <summary>The session's live cancellation source, so the hotkey can cancel the session the user is in.</summary>
    private CancellationTokenSource? _sessionCts;

    /// <summary>Cancels the running session as if Esc was pressed at the top of the toolbox (the Print Screen key again). No-op when idle.</summary>
    public void Cancel() => _sessionCts?.Cancel();

    /// <summary>Rectangle of the most recent capture (physical px), for "repeat last". Persisted, so it survives a restart; use re-validates it against the current desktop.</summary>
    public RectPx? LastRect { get; private set; }

    private void RememberRect(RectPx rect)
    {
        LastRect = rect;
        Prefs.LastCaptureRect = new[] { rect.X, rect.Y, rect.Width, rect.Height };
        _persistPrefs();
    }

    // ---- full session (hotkey 1 / tray) --------------------------------------------------------

    public async Task<bool> RunSessionAsync(bool scroll = false, bool text = false, Action<RectPx>? measured = null, bool menuCapture = false, PickMode initialMode = PickMode.Menu, CaptureLauncherOrigin origin = default)
    {
        if (IsBusy) return false;
        var monitors = MonitorEnumerator.Refresh();
        _sm.TryTransition(AppState.ModeMenu);
        using var cts = new CancellationTokenSource();
        _sessionCts = cts;
        using var overlays = new OverlayHost(monitors, OverlayStyle.From(Prefs));
        using var hook = new InputHook { OwnedCaptureHotkey = _ownedCaptureHotkey };
        hook.PanicEscape = cts.Cancel;   // Esc three times quickly always ends the session, whatever the picker is doing
        var ctx = new PickerContext { Overlays = overlays, Hook = hook, Prefs = Prefs, Uia = _uia, SavePrefs = measured is null ? _persistPrefs : null, DelaySeconds = Prefs.DefaultDelaySeconds, FullTarget = FullScreenTarget.Parse(Prefs.FullScreenTarget), ScrollCapture = scroll };
        if (menuCapture) ctx.DelaySeconds = DelayCycle.ForMenu(Prefs.DefaultDelaySeconds);
        if (text) ctx.DelaySeconds = 0;   // the box is drawn live; a countdown cannot help reading text

        // Watchdog (§11): a stuck overlay must never trap the user. 60 s without input ends the session.
        var dog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        dog.Tick += (_, _) =>
        {
            if (Environment.TickCount64 - hook.LastInputTick > 60_000) { Log.Warn("Watchdog: no input for 60 s, cancelling session"); cts.Cancel(); }
        };

        bool requestedReturn = false;
        try
        {
            overlays.Show();
            hook.Start();
            dog.Start();

            PickResult? result = null;
            var mode = scroll ? PickMode.Element : text ? PickMode.Text : (measured is not null || menuCapture) ? PickMode.Region : initialMode;
            bool enteredToolbox = mode == PickMode.Menu;
            bool finishedPicking = false;
            bool viaMouse = false;   // the switch that armed the next picker came from a bar click
            if (scroll) _sm.TryTransition(AppState.ElementPicking);
            else if (mode != PickMode.Menu) _sm.TryTransition(AppStateMachine.ForMode(mode));
            while (result is null && !finishedPicking)
            {
                PickerBase picker = mode switch
                {
                    PickMode.Element => new ElementPicker(ctx),
                    PickMode.Region => new RegionPicker(ctx, captureOnRelease: measured is null, measureOnly: measured is not null, menuCapture: menuCapture),
                    PickMode.FixedRegion => new FixedRegionPicker(ctx),
                    PickMode.Window => new WindowPicker(ctx),
                    PickMode.FullScreen => new FullScreenPicker(ctx),
                    PickMode.Freehand => new FreehandPicker(ctx),
                    PickMode.Text => new TextRegionPicker(ctx),
                    _ => new MenuPicker(ctx),
                };
                picker.ArmedByMouse = viaMouse;
                viaMouse = false;
                var outcome = await picker.RunAsync(cts.Token);
                switch (outcome.Kind)
                {
                    case PickKind.Cancel:
                        var route = CaptureCancelRouting.Picker(origin, enteredToolbox, mode == PickMode.Menu,
                            measured is not null || menuCapture, cts.IsCancellationRequested);
                        if (route != PickerCancelRoute.Toolbox)
                        {
                            requestedReturn = route == PickerCancelRoute.Origin;
                            finishedPicking = true;
                            break;
                        }
                        ctx.ScrollCapture = false;
                        ctx.ScrollTarget = null;
                        mode = PickMode.Menu;                       // Esc in a picker → mode menu (§3A, §3D.3)
                        _sm.TryTransition(AppState.ModeMenu);
                        break;
                    case PickKind.Switch:
                        if (mode == PickMode.Element || outcome.Next != PickMode.Element)
                        {
                            ctx.ScrollCapture = false;
                            ctx.ScrollTarget = null;
                        }
                        if (outcome.Target is { } t) ctx.FullTarget = t;
                        mode = outcome.Next;   // Text is a picker mode: leaving it returns to capturing images
                        viaMouse = outcome.ViaMouse;
                        if (!_sm.TryTransition(AppStateMachine.ForMode(mode))) Log.Warn($"Illegal state transition to {mode}");
                        break;
                    default:
                        result = outcome.Result;
                        break;
                }
            }

            if (result is not null && measured is not null && !cts.IsCancellationRequested)
            {
                // Measurements use physical picker coordinates only. Do not remember a last
                // capture or route through an image snapshot, clipboard, OCR or exporter.
                hook.Dispose();
                await overlays.CloseAndAwaitAsync();
                measured(result.Rect);
            }
            else if (result is not null && !cts.IsCancellationRequested)
            {
                _sm.TryTransition(AppState.Captured);
                if (mode == PickMode.Text) await FinishTextAsync(result, overlays, hook);
                else requestedReturn = await FinishCaptureAsync(result, ctx, overlays, hook, cts, origin);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Cancelled by the user (Print Screen again, panic Esc, watchdog): not a failure.
            requestedReturn = false;
            Log.Info("Capture session cancelled");
        }
        catch (Exception ex)
        {
            requestedReturn = false;
            Log.Error("Capture session failed", ex);
            _notify("Snipit", "Capture failed: " + ex.Message, null);
        }
        finally
        {
            dog.Stop();
            hook.Dispose();
            await overlays.CloseAndAwaitAsync();
            _sm.ForceIdle();
            _sessionCts = null;
        }
        // Origin return occurs only after the overlay and hook are fully gone and the
        // router is idle. A whole-session cancellation during teardown wins.
        return requestedReturn && !cts.IsCancellationRequested;
    }

    /// <summary>Colour picker: pick a pixel anywhere on screen and copy its colour text to the clipboard.</summary>
    public async Task<bool> RunColorPickAsync(CaptureLauncherOrigin origin = default)
    {
        if (IsBusy) return false;
        _sm.TryTransition(AppState.ModeMenu);
        DispatcherTimer? dog = null;
        OverlayHost? overlays = null;
        var cts = new CancellationTokenSource();
        _sessionCts = cts;
        bool requestedReturn = false;
        try
        {
            var monitors = MonitorEnumerator.Refresh();
            var desktop = VirtualDesktop.Union(monitors);
            // Capture can wait for the graphics backend. Finish before showing overlays or installing hooks.
            var snapshot = await Task.Run(() => CaptureEngine.Capture(desktop, monitors, 0xFF000000u));
            overlays = new OverlayHost(monitors, OverlayStyle.From(Prefs));
            using var hook = new InputHook { OwnedCaptureHotkey = _ownedCaptureHotkey };
            hook.PanicEscape = cts.Cancel;   // Esc three times quickly always ends the session, whatever the picker is doing
            var ctx = new PickerContext { Overlays = overlays, Hook = hook, Prefs = Prefs, Uia = _uia };
            var picker = new ColorPickerPicker(ctx, snapshot, monitors);
            dog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            dog.Tick += (_, _) =>
            {
                if (Environment.TickCount64 - hook.LastInputTick > 60_000) { Log.Warn("Watchdog: no input for 60 s, cancelling colour picker"); cts.Cancel(); }
            };
            overlays.Show();
            hook.Start();
            dog.Start();
            var outcome = await picker.RunAsync(cts.Token);
            requestedReturn = outcome.Kind == PickKind.Cancel && origin.CanReturn && !cts.IsCancellationRequested;
            if (outcome.Kind == PickKind.Picked && picker.Chosen is { } text)
            {
                if (ClipboardWriter.SetText(text)) _notify("Colour copied", text, null);
                else _notify("Snipit", $"Could not reach the clipboard. The colour is {text}.", null);
                _persistPrefs();   // remembers the chosen format
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Cancelled by the user (Print Screen again): not a failure.
            requestedReturn = false;
            Log.Info("Colour picker cancelled");
        }
        catch (Exception ex)
        {
            requestedReturn = false;
            Log.Error("Colour picker failed", ex);
            _notify("Snipit", "Colour picker failed: " + ex.Message, null);
        }
        finally
        {
            dog?.Stop();
            if (overlays is not null) await overlays.CloseAndAwaitAsync();
            _sm.ForceIdle();
            _sessionCts = null;
            requestedReturn &= !cts.IsCancellationRequested;
            cts.Dispose();
        }
        return requestedReturn;
    }

    private async Task<bool> FinishCaptureAsync(PickResult result, PickerContext ctx, OverlayHost overlays, InputHook hook, CancellationTokenSource cts, CaptureLauncherOrigin origin)
    {
        var ct = cts.Token;
        int delay = ctx.DelaySeconds;
        if (delay > 0)
        {
            overlays.HideAll();
            var cursor = MonitorEnumerator.CursorPos();
            var where = VirtualDesktop.MonitorAt(MonitorEnumerator.Current, cursor.X, cursor.Y) ?? MonitorEnumerator.Current[0];
            if (!await DelayTimer.RunAsync(delay, hook, where, ct)) { Log.Info("Countdown cancelled"); return CaptureCancelRouting.Countdown(origin, ct.IsCancellationRequested); }
        }

        // Display layout may have changed during the countdown; recompute and continue (§3D.6).
        var monitors = MonitorEnumerator.Refresh();
        RectPx rect = result.Resolve is null
            ? result.Rect
            : result.Resolve(monitors) ?? (monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0]).Bounds; // target vanished → primary
        rect = rect.Intersect(VirtualDesktop.Union(monitors));
        if (rect.IsEmpty) { _notify("Snipit", "Nothing to capture: the target is no longer on screen.", null); return false; }

        await overlays.HideForCaptureAsync();
        if (ct.IsCancellationRequested) return false;
        CaptureResult cap;
        string? scrollNote = null;
        if (ctx.ScrollCapture)
        {
            if (ctx.ScrollTarget is not { } scrollEl)
            {
                _notify("Scrolling capture", "The scroll target is no longer available. No image was saved.", null);
                return false;
            }
            // The picker has released its input handlers. A normal Esc now cancels
            // the in-flight capture without sending Escape into the target application.
            hook.KeyDown = key =>
            {
                if (key != 0x1B) return false;
                cts.Cancel();
                return true;
            };
            (cap, scrollNote) = await ScrollCapture.CaptureAsync(scrollEl, rect, _uia, monitors, Prefs.MatteArgb, ct);
        }
        else
        {
            cap = CaptureEngine.Capture(rect, monitors, Prefs.MatteArgb);
            if (result.Polygon is { } polygon) cap = MaskOutside(cap, polygon);
            else if (result.Areas is { Count: > 1 } areas) cap = MaskAreas(cap, areas);
        }

        // The capture is done: tear the interface down now, before the clipboard and save work
        // below blocks the UI thread, so the toolbox disappears right away.
        hook.Dispose();
        await overlays.CloseAndAwaitAsync();

        ct.ThrowIfCancellationRequested();
        RememberRect(rect);
        // Captures never open the viewer (owner direction, 2026-11-13): the capture is
        // baked, copied and saved unless redaction failed. The viewer remains for deliberate opens only
        // (a past capture from the tray history).
        ct.ThrowIfCancellationRequested();
        await ExportCaptureAsync(cap, scrollNote);
        return false;
    }

    private async Task ExportCaptureAsync(CaptureResult cap, string? scrollNote = null)
    {
        var (image, text, note) = await ApplyCapturePostProcessAsync(cap.Image, Prefs);
        if (image is null)
        {
            _notify("Capture not saved", note ?? RedactionFailed, null);
            return;
        }
        ImageClipboardResult clipboard = ClipboardWriter.SetImage(image, text);
        if (cap.Megapixels > 100) Log.Info($"Large capture ({cap.Megapixels:F0} MP). Saving may be slow.");

        _sm.TryTransition(AppState.Exporting);
        string path = Exporter.Save(image, Prefs);
        NotifyClipboardFailure(clipboard, path);
        if (note is not null || scrollNote is not null)
            _notify("Snipit", string.Join(" ", new[] { note, scrollNote }.Where(n => n is not null)), path);
        WorkflowRunner.MaybeRun(Prefs, "Capture", path, _notify);
    }

    /// <summary>
    /// Text mode: the picked box is read with the built-in OCR instead of being saved as an image.
    /// The interface is torn down first so the screen is back to normal, then the whole recognised
    /// text goes on the clipboard and the selectable panel opens over the box for narrowing it down.
    /// The picker has already read the screen while the box was drawn, so the read itself only has
    /// to recognise the box: a box too small to hold text never gets here (the picker refuses it
    /// in place), and an empty result is a normal outcome — the panel explains it rather than the
    /// session failing. Only a missing OCR engine is an error, and it is reported, never silent.
    /// </summary>
    private async Task FinishTextAsync(PickResult result, OverlayHost overlays, InputHook hook)
    {
        var monitors = MonitorEnumerator.Refresh();
        RectPx rect = result.Rect.Intersect(VirtualDesktop.Union(monitors));
        if (rect.IsEmpty) { _notify("Snipit", "Nothing to read: the box is off screen.", null); return; }

        // Same teardown-first rule as the image pipeline: nothing of Snipit's may appear in the read.
        hook.Dispose();
        await overlays.CloseAndAwaitAsync();
        RememberRect(rect);

        TextReadResult read;
        try
        {
            var cap = CaptureEngine.Capture(rect, monitors, Prefs.MatteArgb);
            var outcome = await OcrService.RecognizeRoutedAsync(cap.Image);
            var words = outcome.Attempt.Words;
            string? notice = outcome.Used is null ? null : OcrNotice.ForOutcome(outcome);
            if (outcome.FellBack)
                Log.Warn("LensText failed (" + (outcome.LensTextError ?? "no reason given") + "); Windows OCR read this capture.");
            if (words is null)
            {
                // The picker's prescan already read this area of the screen; when only this read
                // failed, those words are still a usable answer for the box the user drew.
                var prescan = result.Words?.Where(w => w.Rect.IntersectsWith(rect)).ToList();
                if (prescan is { Count: > 0 })
                    read = TextRead.From(prescan.Select(w => w with { Rect = w.Rect.Offset(-rect.X, -rect.Y) }).ToList());
                else read = TextReadResult.Failed(outcome.Attempt.Error ?? "the OCR engine is unavailable");
            }
            else read = TextRead.From(words);   // already in the capture's own pixels
            if (read.Error is null) read = read with { Notice = notice };
        }
        catch (Exception ex)
        {
            Log.Error("Text capture failed", ex);
            read = TextReadResult.Failed(ex.Message);
        }

        if (read.Error is not null)
        {
            _notify("Text capture", "No text could be read: " + read.Error, null);
            return;
        }

        bool copied = read.HasText && ClipboardWriter.SetText(read.Text);
        _sm.TryTransition(AppState.Exporting);
        Diagnostics.Channel.Publish(DiagEvent.Now(DiagLevel.Info, "capture", "text.read",
            $"{read.Text.Length} characters in {read.Lines.Count} line(s) from {rect}"));
        var win = new TextSelectWindow(read, rect, monitors, copied);
        win.Show();
        win.Activate();
    }

    /// <summary>The capture pipeline's post-processing — the one place "editing" legitimately happens in a capture tool:
    /// baked pixels at capture time, never a saved-file editor. Border/grayscale plus, when enabled in Settings, the
    /// sensitive-text redaction and the recognized text copied to the clipboard (alongside the image). OCR runs at most
    /// once per capture. A failed text copy leaves the original image; a failed redaction blocks export.</summary>
    internal static async Task<(BitmapSource? Image, string? Text, string? Note)> ApplyCapturePostProcessAsync(BitmapSource image, Preferences prefs, bool allowTextClipboard = true)
    {
        var src = image;
        var effect = AutoEffects.Sanitize(prefs.AutoEffect);
        if (effect != AutoEffects.Default)
        {
            try
            {
                var (px, w, h) = ReadPixels(src);
                AutoEffects.Apply(px, w, h, effect);
                src = FreezeBaked(px, w, h);
            }
            catch (Exception ex) { Log.Error("Auto effect failed", ex); src = image; }
        }

        bool copyText = allowTextClipboard && prefs.CopyTextAfterCapture, redact = prefs.RedactAfterCapture;
        if (!copyText && !redact) return (src, null, null);

        string? text = null, note = null;
        try
        {
            var outcome = await OcrService.RecognizeRoutedAsync(src);
            var words = outcome.Attempt.Words;
            if (words is null)
            {
                if (outcome.Attempt.Error is not null) Log.Warn("Capture-time OCR unavailable: " + outcome.Attempt.Error);
                return redact ? (null, null, RedactionFailed) : (src, null, null);
            }
            if (outcome.Used is { } usedEngine)
                Log.Info("Capture text read by " + OcrEngineChoice.Display(usedEngine) + ".");
            // A fallback is never silent: the toast names the engine that read the capture.
            if (outcome.FellBack) note = OcrNotice.LensTextFallbackText;
            if (copyText)
            {
                var assembled = OcrText.Assemble(words);
                text = assembled.Length == 0 ? null : assembled;
            }
            if (redact)
            {
                var hits = Redactor.Find(words);
                if (hits.Count > 0)
                {
                    var (px, w, h) = ReadPixels(src);
                    Redaction.FillRectangles(px, w, h, hits.Select(h => h.Rect).ToList());
                    src = FreezeBaked(px, w, h);
                    string redactNote = $"Redacted {hits.Count} item(s): {string.Join(", ", hits.GroupBy(h => h.Kind).Select(g => $"{g.Count()} {g.Key}"))}";
                    note = note is null ? redactNote : note + " " + redactNote;
                    // A capture flagged with sensitive text does not put that text on the clipboard.
                    text = null;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Capture-time OCR failed", ex);
            if (redact) return (null, null, RedactionFailed);
        }
        return (src, text, note);
    }

    private const string RedactionFailed = "Snipit could not check for sensitive text. It did not save or copy the capture. Try a smaller area or check the log.";

    private static (byte[] Pixels, int Width, int Height) ReadPixels(BitmapSource image)
    {
        var src = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        src.CopyPixels(px, stride, 0);
        return (px, w, h);
    }

    private static BitmapSource FreezeBaked(byte[] px, int w, int h)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>
    /// A bare region pick with no capture behind it — the Recorder's "Pick region…".
    /// Runs only the region picker over the usual overlays/hook and returns the
    /// dragged rectangle, or null on cancel / while another session is busy.
    /// </summary>
    public async Task<RectPx?> PickRegionAsync()
    {
        if (IsBusy) return null;
        _sm.TryTransition(AppStateMachine.ForMode(PickMode.Region));
        using var cts = new CancellationTokenSource();
        _sessionCts = cts;
        var monitors = MonitorEnumerator.Refresh();
        using var overlays = new OverlayHost(monitors, OverlayStyle.From(Prefs));
        using var hook = new InputHook { OwnedCaptureHotkey = _ownedCaptureHotkey };
        hook.PanicEscape = cts.Cancel;   // Esc three times quickly always ends the session, whatever the picker is doing
        var ctx = new PickerContext { Overlays = overlays, Hook = hook, Prefs = Prefs, Uia = _uia, DelaySeconds = 0, FullTarget = FullScreenTarget.Current };
        var dog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        dog.Tick += (_, _) =>
        {
            if (Environment.TickCount64 - hook.LastInputTick > 60_000) { Log.Warn("Watchdog: no input for 60 s, cancelling region pick"); cts.Cancel(); }
        };
        try
        {
            overlays.Show();
            hook.Start();
            dog.Start();
            var outcome = await new RegionPicker(ctx, captureOnRelease: false).RunAsync(cts.Token);
            return outcome.Kind == PickKind.Picked ? outcome.Result?.Rect : null;
        }
        catch (Exception ex)
        {
            Log.Error("Region pick failed", ex);
            return null;
        }
        finally
        {
            dog.Stop();
            await overlays.CloseAndAwaitAsync();
            _sm.TryTransition(AppState.Idle);
            _sessionCts = null;
        }
    }

    // ---- instant full screen (hotkey 2, §3D.A) ----------------------------------------------------

    public async Task<bool> RunInstantFullScreenAsync(FullScreenTarget? overrideTarget = null, int? overrideDelay = null, CaptureLauncherOrigin origin = default)
    {
        if (IsBusy) return false;
        var monitors = MonitorEnumerator.Refresh();
        var (cx, cy) = MonitorEnumerator.CursorPos();
        var target = overrideTarget ?? FullScreenTarget.Parse(Prefs.FullScreenTarget);
        // "Current monitor" is fixed now, at hotkey time, not after the countdown.
        if (target.Kind == FullScreenKind.CurrentMonitor && VirtualDesktop.MonitorAt(monitors, cx, cy) is { } cur)
            target = FullScreenTarget.Monitor(cur.Index);

        return await RunInstantAsync(ms => VirtualDesktop.ResolveTarget(target, ms, 0, 0)
                                    ?? (ms.FirstOrDefault(m => m.IsPrimary) ?? ms[0]).Bounds,
                              overrideDelay ?? Prefs.DefaultDelaySeconds, "Instant full-screen capture", origin);
    }

    /// <summary>Capture monitor N (1-based) straight to clipboard + file; refuses if it is not connected.</summary>
    public async Task RunMonitorAsync(int n)
    {
        if (IsBusy) return;
        if (VirtualDesktop.ByIndex(MonitorEnumerator.Refresh(), n) is null)
        {
            _notify("Snipit", $"Monitor {n} is not connected.", null);
            return;
        }
        await RunInstantAsync(ms => VirtualDesktop.ByIndex(ms, n)?.Bounds, Prefs.DefaultDelaySeconds, $"Monitor {n} capture");
    }

    /// <summary>Capture the foreground window (frame bounds) straight to clipboard + file.</summary>
    public async Task RunActiveWindowAsync()
    {
        if (IsBusy) return;
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (hwnd == IntPtr.Zero || pid == (uint)Environment.ProcessId)
        {
            _notify("Snipit", "No active window to capture.", null);
            return;
        }
        // Re-read the frame after any countdown: the window may have moved or opened a menu.
        await RunInstantAsync(_ => WindowEnumerator.FrameOf(hwnd) is { IsEmpty: false } f ? f : null,
                              Prefs.DefaultDelaySeconds, "Active-window capture");
    }

    /// <summary>Applies the freehand mask: pixels outside the drawn outline become transparent.</summary>
    private static CaptureResult MaskOutside(CaptureResult cap, IReadOnlyList<(int X, int Y)> polygon)
    {
        var src = cap.Image.Format == System.Windows.Media.PixelFormats.Bgra32
            ? cap.Image
            : new System.Windows.Media.Imaging.FormatConvertedBitmap(cap.Image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        src.CopyPixels(px, stride, 0);
        PolygonMask.ApplyAlpha(px, w, h, polygon, cap.Rect);
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, stride);
        bmp.Freeze();
        return cap with { Image = bmp };
    }

    /// <summary>Multi-area capture: pixels outside every added area become transparent.</summary>
    private static CaptureResult MaskAreas(CaptureResult cap, IReadOnlyList<RectPx> areas)
    {
        var src = cap.Image.Format == System.Windows.Media.PixelFormats.Bgra32
            ? cap.Image
            : new System.Windows.Media.Imaging.FormatConvertedBitmap(cap.Image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        src.CopyPixels(px, stride, 0);
        AreaMask.ApplyAlpha(px, w, h, areas, cap.Rect);
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, stride);
        bmp.Freeze();
        return cap with { Image = bmp };
    }

    /// <summary>Capture the preset region (Settings) in one shot.</summary>
    public async Task<bool> RunPresetAsync(CaptureLauncherOrigin origin = default)
    {
        if (IsBusy) return false;
        if (Prefs.PresetRect is not { Length: 4 } r)
        {
            _notify("Snipit", "No preset region yet. Set one in Settings — it can take your last capture region.", null);
            return false;
        }
        var rect = new RectPx(r[0], r[1], r[2], r[3]);
        return await RunInstantAsync(_ => rect, Prefs.DefaultDelaySeconds, "Preset-region capture", origin);
    }

    /// <summary>Capture the same screen rectangle as the previous capture.</summary>
    public async Task<bool> RunRepeatLastAsync(CaptureLauncherOrigin origin = default)
    {
        if (IsBusy) return false;
        if (LastRect is not { } last)
        {
            _notify("Snipit", "Nothing to repeat yet. Take a capture first.", null);
            return false;
        }
        return await RunInstantAsync(_ => last, Prefs.DefaultDelaySeconds, "Repeat-last capture", origin);
    }

    /// <summary>Shared one-shot pipeline: countdown → resolve → capture → clipboard → file → toast.</summary>
    private async Task<bool> RunInstantAsync(Func<IReadOnlyList<MonitorInfo>, RectPx?> resolve, int delay, string label, CaptureLauncherOrigin origin = default)
    {
        _sm.TryTransition(AppState.FullScreenInstant);
        var cts = new CancellationTokenSource();
        _sessionCts = cts;
        try
        {
            var monitors = MonitorEnumerator.Current;
            if (delay > 0)
            {
                var (cx, cy) = MonitorEnumerator.CursorPos();
                using var hook = new InputHook { OwnedCaptureHotkey = _ownedCaptureHotkey };
                hook.Start();
                var where = VirtualDesktop.MonitorAt(monitors, cx, cy) ?? monitors[0];
                if (!await DelayTimer.RunAsync(delay, hook, where, cts.Token)) return CaptureCancelRouting.Countdown(origin, cts.IsCancellationRequested);
            }

            monitors = MonitorEnumerator.Refresh();
            if (resolve(monitors) is not { } raw)
            {
                _notify("Snipit", "The capture target is gone.", null);
                return false;
            }
            RectPx rect = raw.Intersect(VirtualDesktop.Union(monitors));
            if (rect.IsEmpty) { _notify("Snipit", "The capture target is off screen.", null); return false; }

            if (cts.IsCancellationRequested) return false;
            var cap = CaptureEngine.Capture(rect, monitors, Prefs.MatteArgb);
            RememberRect(rect);
            await ExportCaptureAsync(cap);
        }
        catch (Exception ex)
        {
            Log.Error(label + " failed", ex);
            _notify("Snipit", "Capture failed: " + ex.Message, null);
        }
        finally
        {
            _sessionCts = null;
            cts.Dispose();
            _sm.ForceIdle();
        }
        return false;
    }

    private void NotifyClipboardFailure(ImageClipboardResult clipboard, string path)
    {
        if (clipboard == ImageClipboardResult.Failed)
            _notify("Clipboard unavailable", "Saved " + path, path);
        else if (clipboard == ImageClipboardResult.ImageOnly)
            _notify("JPEG file paste unavailable", "Image copied. Saved " + path, path);
    }
}
