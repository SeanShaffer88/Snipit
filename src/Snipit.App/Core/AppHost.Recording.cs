using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;
using WinForms = System.Windows.Forms;
namespace Snipit;

/// <summary>AppHost — recording part. Split from AppHost.cs; a pure move, no behavior change.</summary>
internal sealed partial class AppHost
{
    private void ShowRecorder(bool focusAudio = false)
    {
        if (_recorderWindow is not null) { _recorderWindow.Activate(); if (focusAudio) _recorderWindow.FocusAudioOptions(); return; }
        _recorderWindow = new RecorderWindow(MonitorEnumerator.Refresh(), _prefs,
            StartRecordingAsync, () => StopRecordingAsync(review: true), paused => _recorder?.SetPaused(paused), RecorderState,
            ScheduleRecording, CancelSchedule, () => _schedReq is not null,
            () => _router.PickRegionAsync(),
            r => { _prefs.RecordingRegion = new[] { r.X, r.Y, r.Width, r.Height }; SavePrefs(); },
            ShowRecordingOutput, () => _recordingStart.Pending, () => _recordingStart.Cancelling || _recordingStart.Poisoned, CancelPendingStart);
        _recorderWindow.Closed += (_, _) =>
        {
            _recordingStart.Cancel(RecordingStartGate.Owner.Manual);
            _recorderWindow = null;
        };
        _recorderWindow.Show();
        if (focusAudio) _recorderWindow.FocusAudioOptions();
    }

    private readonly Dictionary<string, RecordingReviewWindow> _recordingReviews = new(StringComparer.OrdinalIgnoreCase);

    private void ShowRecordingOutput(string path)
    {
        if (!File.Exists(path)) { Notify("Recording missing", "This recording is no longer at the saved path.", null); return; }
        if (!Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            ShowExport(path); // GIF keeps the existing format converter, not a movie preview.
            return;
        }
        if (_recordingReviews.TryGetValue(path, out var open)) { open.Activate(); return; }
        try
        {
            var review = new RecordingReviewWindow(path, FfmpegLocator.Find(_prefs), ShowExport, copy =>
            {
                CaptureLibrary.TrackSaved(copy, LibraryKind.Recording);
                Notify("Trimmed recording saved", Path.GetFileName(copy), copy);
            }, (frame, cancellation) => EditorWindow.OpenRecordingFrameAsync(frame, () => _prefs, SavePrefs, Notify, cancellation));
            _recordingReviews.Add(path, review);
            review.Closed += (_, _) => _recordingReviews.Remove(path);
            review.Show();
        }
        catch (Exception ex)
        {
            _recordingReviews.Remove(path);
            Log.Error("Could not open the recording review", ex);
            Notify("Recording saved", "Review could not open. The original is still saved.", path);
        }
    }

    /// <summary>Starts the recorder; returns an error line for the window, or null on success.</summary>
    private Task<string?> StartRecordingAsync(RecordRequest req) => StartRecordingAsync(req, RecordingStartGate.Owner.Manual);

    private async Task<string?> StartRecordingAsync(RecordRequest req, RecordingStartGate.Owner owner)
    {
        if (_disposed || _upgradeClosing) return "Snipit is closing.";
        if (_recordingStart.Poisoned) return "Recorder cleanup could not be confirmed. Restart Snipit before recording again.";
        if (_recorder is not null || _stopping is not null || _recordingStart.Pending) return "A recording is already running or finishing.";
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            return "Recording needs Windows 10 version 2004 (build 19041) or later.";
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
        var ticket = _recordingStart.TryBegin(owner);
        if (ticket is null) return "A recording is already starting.";
        bool cleanupConfirmed = true;
        bool transferred = false;
        IRecording? rec = null;
        try
        {
            DismissCaptureLauncher();
            rec = req.Gif
                ? await GifRecorder.StartAsync(target, path, req.Fps, crop,
                    new WebcamOptions(req.Webcam, req.WebcamCorner, req.WebcamMirror, req.WebcamRound), req.MaxMinutes * 60, req.MaxMb * 1_000_000L, req.SizeName, startCancellation: ticket.Token)
                : await ScreenRecorder.StartAsync(target, path, req.Fps, crop, new AudioOptions(req.SystemAudio, req.Mic), req.Quality,
                    new WebcamOptions(req.Webcam, req.WebcamCorner, req.WebcamMirror, req.WebcamRound), req.MaxMinutes * 60, req.MaxMb * 1_000_000L, req.SizeName, softwareEncoding: req.SoftwareEncoding, startCancellation: ticket.Token);
            if (!_recordingStart.CanPublish(ticket) || _disposed || _upgradeClosing)
            {
                if (rec is not null)
                {
                    // Dispose discards uncommitted output; never call StopAsync,
                    // which would publish the recording and trigger workflows.
                    try { rec.Dispose(); }
                    catch { cleanupConfirmed = false; throw; }
                    rec = null;
                }
                // Native WGC/transcode stop is not independently confirmed by a
                // successful Dispose. Fail closed until a process restart.
                cleanupConfirmed = false;
                return "Recording start cancelled. Restart Snipit before recording again.";
            }
            if (rec is null) return "Recording could not start (capture or encoder unavailable).";
            rec.LimitReached += OnRecordingLimit;
            _recorder = rec; _recordPath = rec.OutputPath;
            rec = null; // host now owns the recorder
            transferred = true;
            // Ownership transfer and reservation release are one synchronous
            // dispatcher step. A reentrant Stop sees the established recorder.
            _recordingStart.Finish(ticket, true);
            _prefs.RecordingFps = RecordingPlan.ClampFps(req.Fps);
            _prefs.RecordSystemAudio = req.SystemAudio; _prefs.RecordMic = req.Mic;
            _prefs.RecordingQualityName = RecordingQuality.Sanitize(req.Quality);
            // GIF does not modify the user's remembered MP4 encoder choice.
            if (!req.Gif) _prefs.RecordingEncoderName = req.SoftwareEncoding ? RecordingEncoder.Software : RecordingEncoder.Hardware;
            _prefs.RecordingSizeName = RecordingSize.Sanitize(req.SizeName);
            _prefs.RecordWebcam = req.Webcam; _prefs.WebcamCorner = PipLayout.ParseCorner(req.WebcamCorner).ToString();
            _prefs.WebcamMirrored = req.WebcamMirror; _prefs.WebcamRound = req.WebcamRound;
            _prefs.RecordMaxMinutes = Math.Clamp(req.MaxMinutes, 0, 1440); _prefs.RecordMaxMb = Math.Clamp(req.MaxMb, 0, 102400);
            try { SavePrefs(); }
            catch (Exception ex) { Log.Error("Recording started but preferences could not be saved", ex); }
            Log.Info($"Recording started: {path}");
            return null;
        }
        catch (OperationCanceledException) when (!transferred && ticket.Token.IsCancellationRequested)
        {
            // The native prepare operation may already have opened WGC.
            // Cancellation/cleanup is a request, not proof all devices detached.
            cleanupConfirmed = false;
            return "Recording start cancelled. Restart Snipit before recording again.";
        }
        catch (Exception ex)
        {
            // A non-cancellation exception after a cancelled native start
            // cannot be mistaken for proof that every device detached.
            if (transferred)
            {
                Log.Error("Recording started but updating its controls failed", ex);
                return null; // never report a failed start while the host owns one
            }
            if (ticket.Token.IsCancellationRequested) cleanupConfirmed = false;
            Log.Error("Starting the recording failed", ex);
            return "Recording could not start: " + ex.Message;
        }
        finally
        {
            if (rec is not null && cleanupConfirmed)
            {
                try { rec.Dispose(); }
                catch (Exception ex) { cleanupConfirmed = false; Log.Error("Abandoning recording start failed", ex); }
            }
            _recordingStart.Finish(ticket, cleanupConfirmed);
        }
    }

    private void CancelPendingStart()
    {
        var pending = _recordingStart.Cancel();
        if (pending?.Kind == RecordingStartGate.Owner.Scheduled) CancelSchedule();
    }

    private void OnRecordingLimit()
    {
        async Task StopAsync()
        {
            string? path = _recordPath;
            try
            {
                await StopRecordingAsync();
                if (_recordPath is not null) Notify("Recording stopped", "A recording limit was reached.", path);
            }
            catch (Exception ex)
            {
                Log.Error("Stopping the recording at its limit failed", ex);
                Notify("Snipit", "The recording could not be stopped cleanly at its limit. See the log.", path);
            }
        }
        var op = Application.Current.Dispatcher.InvokeAsync(new Func<Task>(StopAsync));
        _ = op.Task.Unwrap().ContinueWith(t => Log.Error("Recording limit handling failed", t.Exception?.GetBaseException()),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>Arms a one-shot scheduled recording; returns an error line for the window, or null on success.</summary>
    private string? ScheduleRecording(RecordRequest req, string atText, string durText)
    {
        if (_recorder is not null || _stopping is not null || _recordingStart.Pending || _recordingStart.Poisoned) return "Finish the current recording first.";
        if (_schedReq is not null) return "A scheduled recording is already armed — cancel it first.";
        if (!TimeSpan.TryParse(atText, out var at) || at < TimeSpan.Zero || at >= TimeSpan.FromDays(1))
            return "Start time must be HH:MM (24-hour).";
        if (!int.TryParse(durText, out int dur) || dur is < 0 or > 600)
            return "Duration must be 0 to 600 minutes (0 = until you stop it).";
        var now = DateTime.Now;
        var start = now.Date + at;
        if (start <= now.AddSeconds(5)) start = start.AddDays(1);
        _scheduleGeneration++;
        _schedReq = req; _schedStart = start; _schedStop = null; _schedStarted = false; _schedDurationMinutes = dur;
        _schedTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _schedTimer.Tick += OnScheduleTick;
        _schedTimer.Start();
        Log.Info($"Recording scheduled for {start:yyyy-MM-dd HH:mm} ({dur} min)");
        return null;
    }

    private void CancelSchedule()
    {
        _scheduleGeneration++;
        _recordingStart.Cancel(RecordingStartGate.Owner.Scheduled);
        _schedTimer?.Stop(); _schedTimer = null;
        _schedReq = null; _schedStop = null; _schedStarted = false;
    }

    /// <summary>
    /// One scheduled-recording tick. A timer handler that throws takes the process down, and a
    /// tick already awaiting a start must not start a second recording — the timer keeps firing
    /// once a second while that await is in flight.
    /// </summary>
    private async void OnScheduleTick(object? sender, EventArgs e)
    {
        if (_schedTicking) return;
        _schedTicking = true;
        try
        {
            if (_schedReq is null) { CancelSchedule(); return; }
            var now = DateTime.Now;
            if (!_schedStarted && now >= _schedStart)
            {
                _schedStarted = true;
                var req = _schedReq;
                long generation = _scheduleGeneration;
                string? err = await StartRecordingAsync(req, RecordingStartGate.Owner.Scheduled);
                if (_disposed || generation != _scheduleGeneration) return;
                if (err is not null) { Log.Error("Scheduled recording failed to start: " + err, null); Notify("Scheduled recording failed", err, null); CancelSchedule(); return; }
                Notify("Recording started", "The scheduled recording is running.", _recordPath);
                _schedStop = _schedDurationMinutes > 0 ? now.AddMinutes(_schedDurationMinutes) : null;
                if (_schedStop is null) CancelScheduleKeepRecording();
            }
            else if (_schedStarted && _schedStop is { } stop && now >= stop)
            {
                await StopRecordingAsync();
                CancelSchedule();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Scheduled recording tick failed", ex);
            Notify("Scheduled recording failed", "The scheduled recording could not continue; it has been cancelled. See the log.", null);
            CancelSchedule();
        }
        finally { _schedTicking = false; }
    }

    private void CancelScheduleKeepRecording()
    {
        _scheduleGeneration++;
        _schedTimer?.Stop(); _schedTimer = null;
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
    private async Task StopRecordingAsync(bool review = false)
    {
        var pending = _recordingStart.Cancel();
        if (pending is not null)
        {
            if (pending.Kind == RecordingStartGate.Owner.Scheduled) CancelSchedule();
            await pending.Cleaned;
            if (_recordingStart.Poisoned && !_disposed)
                Notify("Recording start cancelled", "Restart Snipit before recording again.", null);
            return;
        }
        var inFlight = _stopping;
        if (inFlight is not null) { await inFlight; return; }
        var rec = _recorder;
        if (rec is null) return;
        var mine = StopRecordingCoreAsync(rec, review && !_schedStarted);
        _stopping = mine;
        try { await mine; }
        finally { if (ReferenceEquals(_stopping, mine)) _stopping = null; }
    }

    private async Task StopRecordingCoreAsync(IRecording rec, bool review)
    {
        _recorder = null;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return; // unreachable: a recorder can only exist on 19041+
        string path = rec.OutputPath;
        _recordPath = null; // No saved file until the recorder publishes it.
        try { await rec.StopAsync(); }
        catch (Exception ex)
        {
            Log.Error("Stopping the recording failed", ex);
            rec.Dispose();
            Notify("Recording problem", "The recording was not saved. " + ex.Message, null);
            return;
        }
        _recordPath = path;
        string? warning = rec.Warning;
        rec.Dispose();
        if (warning is not null) Notify("Recording saved with a problem", warning, File.Exists(path) ? path : null);
        else Notify("Recording saved", Path.GetFileName(path), path);
        CaptureLibrary.TrackSaved(path, LibraryKind.Recording);
        WorkflowRunner.MaybeRun(_prefs, "Recording", path, Notify);
        if (review && Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            ShowRecordingOutput(path);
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
