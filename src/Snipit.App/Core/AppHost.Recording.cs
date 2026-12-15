using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;
using WinForms = System.Windows.Forms;
using VideoLease = Snipit.RecorderAdmission<Snipit.IRecording>.Lease;
namespace Snipit;

/// <summary>AppHost — recording part. Split from AppHost.cs; a pure move, no behavior change.</summary>
internal sealed partial class AppHost
{
    private readonly RecorderHostBridge<IRecording>? _videoBridge =
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
        && AppContext.TryGetSwitch("Snipit.ExperimentalRecorderAdmission", out bool enabled) && enabled ? new() : null;
    private VideoLease? _scheduledVideoOwner;
    private Action? _boundVideoLimit;
    private bool _explicitVideoExit;

    private void ShowRecorder()
    {
        if (_recorderWindow is not null) { _recorderWindow.Activate(); return; }
        _recorderWindow = new RecorderWindow(MonitorEnumerator.Refresh(), _prefs,
            StartRecordingAsync, StopRecordingAsync, paused => _recorder?.SetPaused(paused), RecorderState,
            ScheduleRecording, CancelSchedule, () => _schedReq is not null,
            () => _router.PickRegionAsync(),
            r => { _prefs.RecordingRegion = new[] { r.X, r.Y, r.Width, r.Height }; SavePrefs(); },
            path => ShowExport(path), _videoBridge is not null && AppContext.TryGetSwitch("Snipit.ExperimentalWindowGif", out bool windowGif) && windowGif);
        _recorderWindow.Closed += (_, _) => _recorderWindow = null;
        _recorderWindow.Show();
    }

    /// <summary>Starts the recorder; returns an error line for the window, or null on success.</summary>
    private Task<string?> StartRecordingAsync(RecordRequest req) => StartRecordingAsync(req, null);

    private async Task<string?> StartRecordingAsync(RecordRequest req, VideoLease? scheduled)
    {
        if (_recorder is not null || _stopping is not null) return "A recording is already running or finishing.";
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            return "Recording needs Windows 10 version 2004 (build 19041) or later.";
        if (req.Window.HasValue && (_videoBridge is null || !req.Gif || req.UseRegion || scheduled is not null)) return "Choose a window for a manual GIF recording.";
        DismissCaptureLauncher();
        MonitorInfo target = req.Monitor;
        RectPx? crop = null;
        if (req.UseRegion)
        {
            if (req.RegionRect is not { } region) return "No recording region — pick one in the Recorder first.";
            var monitorsNow = MonitorEnumerator.Refresh();
            if (RegionCrop.Resolve(region, monitorsNow) is not { } hit) return "The recording region is not on any current monitor.";
            target = monitorsNow[hit.MonitorIndex]; crop = hit.Crop;
        }
        DateTime time = DateTime.Now;
        string path = Exporter.AutomaticPath(_prefs, req.Gif ? RecordingPlan.GifFileName(time) : RecordingPlan.FileName(time), time);
        async Task<IRecording?> CreateAsync(CancellationToken startupToken = default, Action<RecordingOutput>? trackPendingOutput = null)
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return null;
            return req.Gif
                ? await GifRecorder.StartAsync(target, path, req.Fps, crop,
                    new WebcamOptions(req.Webcam, req.WebcamCorner, req.WebcamMirror, req.WebcamRound), req.MaxMinutes * 60, req.MaxMb * 1_000_000L, req.SizeName, trackPendingOutput, req.Window).ConfigureAwait(false)
                : await ScreenRecorder.StartAsync(target, path, req.Fps, crop, new AudioOptions(req.SystemAudio, req.Mic), req.Quality,
                    new WebcamOptions(req.Webcam, req.WebcamCorner, req.WebcamMirror, req.WebcamRound), req.MaxMinutes * 60, req.MaxMb * 1_000_000L, req.SizeName, startupToken: startupToken, trackPendingOutput: trackPendingOutput).ConfigureAwait(false);
        }
        try
        {
            if (_videoBridge is { } bridge)
            {
                VideoLease? owner = scheduled;
                if (owner is null)
                {
                    if (req.Window is { } chosen)
                    {
                        var observed = Native.WindowEnumerator.Observe(chosen);
                        if (observed is not { CanStart: true }) return "Choose a visible window between 16 × 16 and 960 × 540 pixels.";
                        owner = bridge.ReserveWindow(chosen, observed);
                    }
                    else owner = bridge.ReserveManual(req.Gif);
                    if (owner is null) return "A recording is already scheduled, starting, running or finishing.";
                }
                else if (!bridge.BeginSchedule(owner)) return "The scheduled recording was cancelled.";

                void TrackPendingOutput(RecordingOutput output) => bridge.TrackPendingOutput(owner, () =>
                {
                    try { output.DiscardPending(); }
                    catch (IOException ex) { Log.Error("Could not discard pending recording output", ex); }
                    catch (UnauthorizedAccessException ex) { Log.Error("Could not discard pending recording output", ex); }
                });
                var started = await bridge.StartAsync(owner, () => CreateAsync(owner.StartupToken, TrackPendingOutput), DispatchVideoAttachAsync,
                    BindOwnedRecording, session => Task.Run(session.Dispose));
                if (!started.Attached) return started.Cancelled ? "Recording start cancelled."
                    : "Recording could not start (capture or encoder unavailable).";
            }
            else
            {
                var rec = await CreateAsync();
                if (rec is null) return "Recording could not start (capture or encoder unavailable).";
                rec.LimitReached += OnRecordingLimit;
                _recorder = rec; _recordPath = rec.OutputPath;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Starting the recording failed", ex);
            return "Recording could not start: " + ex.Message;
        }
        _prefs.RecordingFps = RecordingPlan.ClampFps(req.Fps);
        _prefs.RecordSystemAudio = req.SystemAudio; _prefs.RecordMic = req.Mic;
        _prefs.RecordingQualityName = RecordingQuality.Sanitize(req.Quality);
        _prefs.RecordingSizeName = RecordingSize.Sanitize(req.SizeName);
        if (req.Window is null) _prefs.RecordWebcam = req.Webcam;
        _prefs.WebcamCorner = PipLayout.ParseCorner(req.WebcamCorner).ToString();
        _prefs.WebcamMirrored = req.WebcamMirror; _prefs.WebcamRound = req.WebcamRound;
        _prefs.RecordMaxMinutes = Math.Clamp(req.MaxMinutes, 0, 1440); _prefs.RecordMaxMb = Math.Clamp(req.MaxMb, 0, 102400); SavePrefs();
        Log.Info($"Recording started: {path}");
        return null;
    }

    private static async Task<bool> DispatchVideoAttachAsync(Func<bool> attach)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return false;
        if (dispatcher.CheckAccess()) return attach();
        try { return await dispatcher.InvokeAsync(attach).Task.ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
    }

    private void BindOwnedRecording(IRecording rec, VideoLease owner)
    {
        string path = rec.OutputPath;
        Action handler = () => OnRecordingLimit(owner, rec.WindowStopReason);
        rec.LimitReached += handler;
        _boundVideoLimit = handler;
        _recorder = rec; _recordPath = path;
        if (rec.WindowStopReason is not null) handler();
    }

    private void OnRecordingLimit() => OnRecordingLimit(null);

    private void OnRecordingLimit(VideoLease? owner, string? reason = null)
    {
        async Task StopAsync()
        {
            string? path = _recordPath;
            try
            {
                if (_videoBridge is { } bridge && owner is not null)
                {
                    var stop = await bridge.StopAsync(owner, rec => StopRecordingCoreAsync(rec));
                    if (stop is { Action: RecorderStopAction.Finalize, Result: { Outcome: RecorderOutcome.Saved } })
                        Notify("Recording stopped", reason ?? "A recording limit was reached.", stop.Value.Result.SavedPath);
                    return;
                }
                await StopRecordingAsync();
                if (_recordPath is not null) Notify("Recording stopped", "A recording limit was reached.", path);
            }
            catch (Exception ex)
            {
                Log.Error("Stopping the recording at its limit failed", ex);
                Notify("Snipit", "The recording could not be stopped cleanly at its limit. See the log.", path);
            }
        }
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        var op = dispatcher.InvokeAsync(new Func<Task>(StopAsync));
        _ = op.Task.Unwrap().ContinueWith(t => Log.Error("Recording limit handling failed", t.Exception?.GetBaseException()),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>Arms a one-shot scheduled recording; returns an error line for the window, or null on success.</summary>
    private string? ScheduleRecording(RecordRequest req, string atText, string durText)
    {
        if (req.Window.HasValue) return "Window GIF supports manual recording only.";
        if (_recorder is not null) return "A recording is already running.";
        if (_schedReq is not null) return "A scheduled recording is already armed — cancel it first.";
        if (!TimeSpan.TryParse(atText, out var at) || at < TimeSpan.Zero || at >= TimeSpan.FromDays(1))
            return "Start time must be HH:MM (24-hour).";
        if (!int.TryParse(durText, out int dur) || dur is < 0 or > 600)
            return "Duration must be 0 to 600 minutes (0 = until you stop it).";
        var now = DateTime.Now;
        var start = now.Date + at;
        if (start <= now.AddSeconds(5)) start = start.AddDays(1);
        if (_videoBridge is { } bridge)
        {
            _scheduledVideoOwner = bridge.ArmSchedule();
            if (_scheduledVideoOwner is null) return "A recording is already scheduled, starting, running or finishing.";
        }
        _schedReq = req; _schedStart = start; _schedStop = null; _schedStarted = false; _schedDurationMinutes = dur;
        _schedTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _schedTimer.Tick += OnScheduleTick;
        _schedTimer.Start();
        Log.Info($"Recording scheduled for {start:yyyy-MM-dd HH:mm} ({dur} min)");
        return null;
    }

    private void CancelSchedule()
    {
        if (_videoBridge is { } bridge && _scheduledVideoOwner is { } owner) bridge.CancelSchedule(owner);
        CancelScheduleKeepRecording();
    }

    /// <summary>
    /// One scheduled-recording tick. A timer handler that throws takes the process down, and a
    /// tick already awaiting a start must not start a second recording — the timer keeps firing
    /// once a second while that await is in flight.
    /// </summary>
    private async void OnScheduleTick(object? sender, EventArgs e)
    {
        if (_schedTicking || (_videoBridge is not null && (_schedTimer is null || !ReferenceEquals(_schedTimer, sender)))) return;
        var owner = _scheduledVideoOwner;
        bool OwnsThisTimer() => _videoBridge is null ||
            (ReferenceEquals(_schedTimer, sender) && ReferenceEquals(_scheduledVideoOwner, owner));
        _schedTicking = true;
        try
        {
            if (_schedReq is null) { CancelSchedule(); return; }
            var now = DateTime.Now;
            if (!_schedStarted && now >= _schedStart)
            {
                _schedStarted = true;
                var req = _schedReq;
                string? err = await StartRecordingAsync(req, owner);
                if (!OwnsThisTimer()) return;
                if (err is not null) { Log.Error("Scheduled recording failed to start: " + err, null); Notify("Scheduled recording failed", err, null); CancelSchedule(); return; }
                Notify("Recording started", "The scheduled recording is running.", _recordPath);
                _schedStop = _schedDurationMinutes > 0 ? now.AddMinutes(_schedDurationMinutes) : null;
                if (_schedStop is null) CancelScheduleKeepRecording();
            }
            else if (_schedStarted && _schedStop is { } stop && now >= stop)
            {
                if (_videoBridge is { } bridge && owner is not null)
                    await bridge.StopAsync(owner, rec => StopRecordingCoreAsync(rec));
                else await StopRecordingAsync();
                if (OwnsThisTimer()) CancelSchedule();
            }
        }
        catch (Exception ex)
        {
            if (!OwnsThisTimer()) return;
            Log.Error("Scheduled recording tick failed", ex);
            Notify("Scheduled recording failed", "The scheduled recording could not continue; it has been cancelled. See the log.", null);
            CancelSchedule();
        }
        finally { _schedTicking = false; }
    }

    private void CancelScheduleKeepRecording()
    {
        if (_schedTimer is { } timer)
        {
            timer.Stop();
            timer.Tick -= OnScheduleTick;
            _schedTimer = null;
        }
        _scheduledVideoOwner = null;
        _schedReq = null; _schedStop = null; _schedStarted = false;
    }

    private (bool Recording, string? Path, TimeSpan Elapsed, bool Paused) RecorderState()
    {
        if (_recorder is null) return (false, _recordPath, TimeSpan.Zero, false);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return (true, _recordPath, TimeSpan.Zero, false);
        return (true, _recordPath, _recorder.Elapsed, _recorder.IsPaused);
    }

    /// <summary>
    /// Stops the running recorder exactly once. The tray item and the Recorder window can both
    /// ask at the same moment (and a scheduled stop can land with them), and two concurrent
    /// stops would mux the same recording twice and race the same output file — the second call
    /// joins the first one instead.
    /// </summary>
    private async Task StopRecordingAsync()
    {
        if (_videoBridge is { } bridge)
        {
            if (bridge.RunningOrStarting is { } owner) await bridge.StopAsync(owner, rec => StopRecordingCoreAsync(rec));
            return;
        }
        var inFlight = _stopping;
        if (inFlight is not null) { await inFlight; return; }
        var rec = _recorder;
        if (rec is null) return;
        var mine = StopRecordingCoreAsync(rec);
        _stopping = mine;
        try { await mine; }
        finally { if (ReferenceEquals(_stopping, mine)) _stopping = null; }
    }

    private async Task<RecorderResult> StopRecordingCoreAsync(IRecording rec, bool notify = true)
    {
        if (ReferenceEquals(_recorder, rec) && _boundVideoLimit is { } handler)
        {
            rec.LimitReached -= handler;
            _boundVideoLimit = null;
        }
        _recorder = null;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return new(RecorderOutcome.Failed);
        string path = rec.OutputPath;
        _recordPath = null; // No saved file until the recorder publishes it.
        try { await rec.StopAsync(); }
        catch (Exception ex)
        {
            Log.Error("Stopping the recording failed", ex);
            rec.Dispose();
            if (notify) Notify("Recording problem", "The recording was not saved. " + ex.Message, null);
            return new(RecorderOutcome.Failed);
        }
        _recordPath = path;
        string? warning = rec.Warning;
        rec.Dispose();
        if (!notify) return new(RecorderOutcome.Saved, path);
        if (warning is not null) Notify("Recording saved with a problem", warning, File.Exists(path) ? path : null);
        else Notify("Recording saved", Path.GetFileName(path), path);
        CaptureLibrary.TrackSaved(path, LibraryKind.Recording);
        WorkflowRunner.MaybeRun(_prefs, "Recording", path, Notify);
        return new(RecorderOutcome.Saved, path);
    }

    private void OnVideoDispatcherShutdown(object? sender, EventArgs args) => _videoBridge?.SealExternalShutdown();

    private async Task ExitFromTrayAsync()
    {
        if (_videoBridge is { } bridge)
        {
            if (_explicitVideoExit) return;
            _explicitVideoExit = true;
            CancelScheduleKeepRecording();
            try { await bridge.ShutdownAsync(rec => StopRecordingCoreAsync(rec, notify: false)); }
            catch (Exception ex) { Log.Error("Stopping the recording on tray exit failed", ex); }
        }
        Application.Current.Shutdown();
    }

    // ---- interval capture ----------------------------------------------------------------------

    private async Task ToggleIntervalAsync()
    {
        if (_interval is not null) { _interval.Cancel(); return; }
        if (_router.IsBusy) { Notify("Snipit", "Finish the current capture first.", null); return; }

        var prefs = _prefs;
        int seconds = IntervalPlan.SanitizeSeconds(prefs.IntervalSeconds);
        var target = IntervalCapture.ResolveStartTarget(FullScreenTarget.Parse(prefs.FullScreenTarget));
        DateTime time = DateTime.Now;
        string folder = Path.Combine(Exporter.DatedOutputFolder(prefs, time), IntervalPlan.FolderName(time));
        _interval = new CancellationTokenSource();
        var ct = _interval.Token;
        Notify("Interval capture started", $"Every {seconds} s into {folder}. Stop it from the tray menu.", folder);

        int shots = 0, failures = 0;
        // GIF/APNG runs become ONE animated file (looping, frame delay = the interval), not stills.
        // Disposed explicitly in finally, before the completion notice, so the file is final by then.
        var gif = AnimationPlan.Kind(prefs.ImageFormat) == "gif" ? new AnimatedGifSink(folder) : null;
        var apng = AnimationPlan.Kind(prefs.ImageFormat) == "apng" ? new AnimatedApngSink(folder) : null;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
            do
            {
                if (!_router.IsBusy)   // never fight an interactive capture; that tick is skipped
                {
                    try
                    {
                        if (gif is not null)
                        {
                            var cap = await IntervalCapture.CaptureBitmapAsync(prefs, target, ct);
                            if (!gif.Add(cap, GifPlan.DelayHundredths(seconds)))
                                throw new InvalidOperationException("Frame size changed during the run (display layout changed).");
                        }
                        else if (apng is not null)
                        {
                            var cap = await IntervalCapture.CaptureBitmapAsync(prefs, target, ct);
                            if (!apng.Add(cap, GifPlan.DelayHundredths(seconds)))
                                throw new InvalidOperationException("Frame size changed during the run (display layout changed).");
                        }
                        else await IntervalCapture.CaptureOnceAsync(prefs, target, folder, shots + 1, ct);
                        shots++; failures = 0;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                    {
                        Log.Error("Interval frame failed", ex);
                        if (++failures >= 3) { Notify("Interval capture stopped", "Three frames in a row failed. See the log.", null); break; }
                    }
                }
                if (shots >= IntervalPlan.MaxShots) { Notify("Interval capture stopped", $"Reached {IntervalPlan.MaxShots} frames.", folder); break; }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { /* user stopped it */ }
        finally
        {
            gif?.Dispose();
            apng?.Dispose();
            _interval.Dispose();
            _interval = null;
            string? animPath = gif is not null && gif.Frames > 0 ? gif.FinalPath : apng is not null && apng.Frames > 0 ? apng.FinalPath : null;
            if (shots > 0) CaptureLibrary.TrackSaved(animPath ?? folder, animPath is null ? LibraryKind.Frames : LibraryKind.Recording);
            Notify("Interval capture finished",
                   animPath is not null ? $"{shots} frame(s) animated in {animPath}" : $"{shots} frame(s) in {folder}",
                   animPath ?? folder);
        }
    }

}
