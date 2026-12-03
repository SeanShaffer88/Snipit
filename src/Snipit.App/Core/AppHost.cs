using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;
using WinForms = System.Windows.Forms;

namespace Snipit;

/// <summary>Owns tray icon, hotkeys, preferences and the router for the process lifetime.</summary>
internal sealed class AppHost : IDisposable
{
    private readonly HotkeyManager _hotkeys = new();
    private readonly UiaWorker _uia = new();
    private readonly WinForms.NotifyIcon _tray;
    private readonly ModeRouter _router;
    private Preferences _prefs;
    private string? _lastPath;
    private SettingsWindow? _settings;
    private CaptureLauncherWindow? _captureLauncher;
    private bool _launcherNeedsFlush;
    private RecorderWindow? _recorderWindow;
    private IRecording? _recorder;
    private string? _recordPath;
    private System.Windows.Threading.DispatcherTimer? _schedTimer;
    private RecordRequest? _schedReq;
    private DateTime _schedStart;
    private DateTime? _schedStop;
    private bool _schedStarted;
    private int _schedDurationMinutes;
    private WinForms.ToolStripMenuItem? _historyItem;
    private readonly CommandHost _commands;
    private CancellationTokenSource? _interval;
    private readonly EventWaitHandle _showSignal = new(false, EventResetMode.AutoReset, Program.ShowEventName);
    private readonly RegisteredWaitHandle _showWait;

    public AppHost()
    {
        _prefs = PrefsStore.Load(AppPaths.PrefsPath, out string? warn);
        if (WorkflowTrust.IsTampered(_prefs, TrustKey.Get()))
        {
            _prefs.WorkflowsLocked = true;
            warn = (warn is null ? "" : warn + " ") + "Workflow and editor settings changed outside Snipit, so they are paused. Open Settings and press Save to approve them.";
            Log.Warn("Workflow settings changed outside Snipit; program-launching steps are blocked until the user saves Settings.");
        }
        else WorkflowTrust.Approve(_prefs, TrustKey.Get());
        _router = new ModeRouter(_prefs, _uia, Notify, SavePrefs);
        Program.UiErrorReported += msg => Application.Current?.Dispatcher.InvokeAsync(() => Notify("Snipit", "Something went wrong and was contained: " + msg + ". Details are in the log.", null));
        _commands = new CommandHost(Notify);
        RegisterCommands();

        using var iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico");
        _tray = new WinForms.NotifyIcon
        {
            Icon = iconStream is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(iconStream),
            Text = "Snipit", Visible = true,
            ContextMenuStrip = BuildMenu(),
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
                _commands.Run(CommandIds.CaptureToolbox);
        };
        _tray.BalloonTipClicked += (_, _) => OpenLastFolder();
        _tray.Visible = _prefs.ShowTrayIcon;
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) =>
            Application.Current?.Dispatcher.InvokeAsync(() => { RestoreTrayIcon(); ShowSettings(); }),
            null, Timeout.Infinite, executeOnlyOnce: false);
        // Print Screen is Snipit's only global hotkey, unconditionally (owner
        // direction, 2026-11-13 — no other hotkeys, no setting, no conflict errors):
        // the Windows "Print Screen opens Snipping Tool" switch is turned off for
        // as long as Snipit runs, and Dispose restores it on exit. The switch's
        // original state is recorded once and kept across runs, so a crash cannot
        // make a later start mistake the leftover override for the original state.
        try
        {
            if (!_prefs.PrintScreenPriorRecorded)
            {
                _prefs.PrintScreenSnippingPrior = PrintScreenKey.Read() ?? -1;
                _prefs.PrintScreenPriorRecorded = true;
                SavePrefs();
            }
            PrintScreenKey.Write(0);   // assert every start: the switch may have been flipped back outside Snipit
        }
        catch (Exception ex) { Log.Error("Could not apply the Print Screen override", ex); }

        _hotkeys.HotkeyPressed += id =>
        {
            if (id != HotkeyManager.IdMenu) return;
            _commands.Run(CommandIds.CapturePrintScreen);
        };
        _hotkeys.RegisterPrintScreen();
        if (warn is not null) Notify("Snipit", warn, null);
        MonitorEnumerator.Refresh();
        Log.Info("Snipit started");
        _ = Task.Run(WgcCapture.Prewarm);   // §1.4: warm the WGC pipeline so the first capture is not the slow one
    }

    private WinForms.ContextMenuStrip BuildMenu()
    {
        var m = new WinForms.ContextMenuStrip();
        bool HighContrast() => _prefs.HighContrastHighlight || System.Windows.SystemParameters.HighContrast;
        m.Opening += (_, _) =>
        {
            RefillMenu(m);
            RebuildHistory();
            TrayMenuTheme.Apply(m, HighContrast());   // the history submenu is rebuilt above; recolour it
        };
        RefillMenu(m);
        TrayMenuTheme.Apply(m, HighContrast());
        return m;
    }

    /// <summary>
    /// Rebuilds every item from the command registry, so the menu holds no state of its
    /// own: titles, enablement and check marks are read from the commands at open time.
    /// </summary>
    private void RefillMenu(WinForms.ContextMenuStrip m)
    {
        m.Items.Clear();
        bool first = true;
        foreach (string category in _commands.Categories)
        {
            if (!first) m.Items.Add(new WinForms.ToolStripSeparator());
            first = false;
            m.Items.Add(TrayMenuTheme.Header(category));
            foreach (var (def, enabled, _, checkedOn, title) in _commands.Rows(category))
            {
                if (def.Id == CommandIds.CapturePrintScreen) continue;   // the hotkey's behaviour, not a menu row
                if (def.Id == CommandIds.LibraryRecent)
                {
                    _historyItem = new WinForms.ToolStripMenuItem(title) { ToolTipText = def.Description };
                    m.Items.Add(_historyItem);
                    continue;
                }
                var item = new WinForms.ToolStripMenuItem(title)
                {
                    ToolTipText = def.Description,
                    Enabled = enabled,
                    Checked = checkedOn,
                };
                item.Click += (_, _) => _commands.Run(def.Id);
                m.Items.Add(item);
            }
        }
    }

    /// <summary>The command catalog for this host: one entry per user-facing action, ids from CommandIds.</summary>
    private void RegisterCommands()
    {
        const string cap = "Capture", rec = "Record", lib = "Library", app = "App";

        _commands.Register(new CommandDef(CommandIds.ShowLauncher, "Show capture launcher", cap,
            "Open the capture launcher at the top of the screen."), ShowCaptureLauncher);
        _commands.Register(new CommandDef(CommandIds.CaptureToolbox, "Capture…", cap,
            "Open the capture toolbox."), CaptureSessionAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureQuickModeToggle, "Quick Mode", cap,
            "Print Screen immediately captures the full-screen target set in Settings and copies and saves the image."),
            ToggleQuickMode, isToggle: true, isChecked: () => _prefs.QuickMode);
        _commands.Register(new CommandDef(CommandIds.CaptureText, "Copy text from screen…", cap,
            "Drag a box around on-screen text: Snipit reads it with the built-in OCR and opens it for selecting and copying."), CaptureTextAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureScrolling, "Scrolling capture…", cap,
            "Pick a scrollable element and capture its full content as one tall image."), CaptureScrollingAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureColor, "Pick colour…", cap,
            "Pick any pixel on screen: shows its colour in a magnifier and copies it as HEX, RGB, HTML, C++ or Delphi text (1-5 or Tab changes the format)."), CaptureColorAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureFullScreen, "Full screen now", cap,
            "Capture the configured monitor, then copy and save the image."), CaptureFullScreenAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureAllScreens, "Capture all screens", cap,
            "Capture all connected monitors, then copy and save the image."), CaptureAllScreensAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureRepeatLast, "Repeat last capture", cap,
            "Capture the same screen rectangle as the previous capture."), CaptureRepeatLastAsync);
        _commands.Register(new CommandDef(CommandIds.CapturePresetRegion, "Capture preset region", cap,
            "Capture the preset region set in Settings."), CapturePresetAsync);
        _commands.Register(new CommandDef(CommandIds.CapturePrintScreen, "Print Screen", cap,
            "The Print Screen hotkey: cancel the open session, capture instantly in Quick Mode, or open the toolbox."), RunPrintScreenCommand);

        _commands.Register(new CommandDef(CommandIds.RecordScreen, "Record screen…", rec,
            "Record a monitor (or the last capture region) to an MP4 video."), ShowRecorder);
        _commands.Register(new CommandDef(CommandIds.RecordIntervalToggle, "Start interval capture", rec,
            "Capture the configured monitor every N seconds into a new folder. Click again to stop."),
            ToggleIntervalCommandAsync, title: () => _interval is not null ? "Stop interval capture" : "Start interval capture");
        _commands.Register(new CommandDef(CommandIds.RecordStop, "Stop recording", rec,
            "Finish the current recording and save the MP4."),
            StopRecordingCommandAsync, enabled: () => _recorder is not null);
        _commands.Register(new CommandDef(CommandIds.RecordExport, "Export with FFmpeg…", rec,
            "Convert a recording or GIF to WebM, AV1, MKV, a palette GIF or audio-only, using the bundled FFmpeg."), ShowExport);

        _commands.Register(new CommandDef(CommandIds.LibraryRecent, "Recent captures", lib,
            "Reopen a recent capture in the viewer (recordings play in your default player)."),
            () => { });
        _commands.Register(new CommandDef(CommandIds.LibraryOpenImage, "Open image…", lib,
            "Choose an image to open in the editor."), () => DispatchCaptureAction(OpenImage));
        _commands.Register(new CommandDef(CommandIds.LibraryOpenOutput, "Open output folder", lib,
            "Open the folder where captures are saved."), () => OpenFolder(Exporter.OutputFolder(_prefs)));
        _commands.Register(new CommandDef(CommandIds.LibraryOpenLog, "Open log folder", lib,
            "Logs stay on this computer."), () => OpenFolder(AppPaths.LogDir));
        _commands.Register(new CommandDef(CommandIds.LibraryImagesPdf, "Combine images into a PDF…", lib,
            "Choose several images and combine them into one PDF document in the output folder."), CombineImagesToPdf);

        _commands.Register(new CommandDef(CommandIds.AppSettings, "Settings…", app,
            "Output folder, capture delay, full-screen target and more."), ShowSettings);
        _commands.Register(new CommandDef(CommandIds.AppHideTray, "Hide tray icon", app,
            "Hide the tray icon. Run Snipit again (for example from the Start menu) to bring it back."), HideTrayIcon);
        _commands.Register(new CommandDef(CommandIds.AppPrintScreenBack, "Give Print Screen back", app,
            "Hand the Print Screen key back to Windows now (Snipping Tool). Snipit takes it again the next time it starts."), GivePrintScreenBack);
        _commands.Register(new CommandDef(CommandIds.AppExit, "Exit", app,
            "Quit Snipit. Print Screen goes back to what it did before."),
            () => Application.Current.Shutdown());
    }

    private void ToggleQuickMode()
    {
        _prefs.QuickMode = !_prefs.QuickMode;
        SavePrefs();
    }

    private void ShowExport()
    {
        var win = new ExportWindow(_recordPath, _prefs, Notify);
        win.Show();
        win.Activate();
    }

    private void RunPrintScreenCommand() =>
        DispatchCaptureAction(() =>
        {
            // Print Screen again while a session is open = undo the activation: cancel the toolbox.
            if (_router.IsBusy) { _router.Cancel(); return; }
            _ = _prefs.QuickMode ? _router.RunInstantFullScreenAsync(overrideDelay: 0) : _router.RunSessionAsync();
        });

    private Task CaptureSessionAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync());
    private Task CaptureTextAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync(text: true));
    private Task CaptureScrollingAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync(scroll: true));
    private Task CaptureColorAsync() => DispatchCaptureActionAsync(() => _router.RunColorPickAsync());
    private Task CaptureFullScreenAsync() => DispatchCaptureActionAsync(() => _router.RunInstantFullScreenAsync());
    private Task CaptureAllScreensAsync() => DispatchCaptureActionAsync(() => _router.RunInstantFullScreenAsync(FullScreenTarget.All));
    private Task CaptureRepeatLastAsync() => DispatchCaptureActionAsync(() => _router.RunRepeatLastAsync());
    private Task CapturePresetAsync() => DispatchCaptureActionAsync(() => _router.RunPresetAsync());
    private Task ToggleIntervalCommandAsync() => DispatchCaptureActionAsync(ToggleIntervalAsync);
    private Task StopRecordingCommandAsync() => StopRecordingAsync();

    private void ShowCaptureLauncher()
    {
        if (_router.IsBusy || _recorder is not null || _interval is not null)
        {
            Notify("Snipit", "Finish the active capture before opening the launcher.", null);
            return;
        }
        if (_captureLauncher is not null) { _captureLauncher.Activate(); return; }
        var monitors = MonitorEnumerator.Refresh();
        var (x, y) = MonitorEnumerator.CursorPos();
        var monitor = VirtualDesktop.MonitorAt(monitors, x, y) ?? monitors.FirstOrDefault();
        if (monitor is null) return;
        var launcher = new CaptureLauncherWindow(monitor, DispatchCaptureAction,
            ("Capture…", "\uE722", () => _commands.Run(CommandIds.CaptureToolbox)),
            ("All screens", "\uE7F4", () => _commands.Run(CommandIds.CaptureAllScreens)),
            ("Record screen…", "\uE7C8", () => _commands.Run(CommandIds.RecordScreen)),
            ("Open image…", "\uE8B7", () => _commands.Run(CommandIds.LibraryOpenImage)),
            ("Settings…", "\uE713", () => _commands.Run(CommandIds.AppSettings)));
        _captureLauncher = launcher;
        launcher.Closed += (_, _) =>
        {
            _captureLauncher = null;
            _launcherNeedsFlush = true;
        };
        launcher.Show();
    }

    /// <summary>Runs a capture action after (optionally) dismissing the launcher, keeping UI-thread affinity, and returns the work's task so failures can be observed.</summary>
    private async Task DispatchCaptureActionAsync(Func<Task> action)
    {
        if (_captureLauncher is null && !_launcherNeedsFlush)
        {
            await action();
            return;
        }
        _captureLauncher?.Close();
        await Application.Current.Dispatcher.InvokeAsync(async () =>
        {
            DismissCaptureLauncher();
            await action();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void DispatchCaptureAction(Action action) =>
        _ = DispatchCaptureActionAsync(() => { action(); return Task.CompletedTask; });

    private void DismissCaptureLauncher()
    {
        _captureLauncher?.Close();
        if (!_launcherNeedsFlush) return;
        _launcherNeedsFlush = false;
        CaptureLauncherWindow.FlushDismissal();
    }

    private static readonly string[] HistoryExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".mp4" };

    /// <summary>Rebuilds the Recent captures submenu from the output folder (timestamp-named stills and recordings, newest first).</summary>
    private void RebuildHistory()
    {
        if (_historyItem is null) return;
        _historyItem.DropDownItems.Clear();
        var files = new List<FileInfo>();
        try
        {
            var dir = new DirectoryInfo(Exporter.OutputFolder(_prefs));
            if (dir.Exists)
                foreach (var f in dir.EnumerateFiles())
                {
                    string n = f.Name;
                    bool ours = n.StartsWith("recording-", StringComparison.OrdinalIgnoreCase)
                        || (n.Length > 15 && char.IsDigit(n[0]) && char.IsDigit(n[7]) && n[8] == '-');
                    if (ours && HistoryExtensions.Contains(f.Extension.ToLowerInvariant())) files.Add(f);
                }
        }
        catch (Exception ex) { Log.Warn("History scan failed: " + ex.Message); }
        files.Sort((a, b) => b.LastWriteTime.CompareTo(a.LastWriteTime));
        if (files.Count == 0)
        {
            _historyItem.DropDownItems.Add(new WinForms.ToolStripMenuItem("No captures yet") { Enabled = false });
            return;
        }
        foreach (var f in files.Take(10))
        {
            string path = f.FullName;
            var item = new WinForms.ToolStripMenuItem($"{f.Name} · {f.LastWriteTime:HH:mm}") { ToolTipText = path };
            item.Click += (_, _) => OpenHistoryFile(path);
            _historyItem.DropDownItems.Add(item);
        }
    }

    private void OpenHistoryFile(string path)
    {
        bool recording = Path.GetFileName(path).StartsWith("recording-", StringComparison.OrdinalIgnoreCase)
                         || path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
        if (recording)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Notify("Snipit", "Could not open that recording: " + ex.Message, null); }
            return;
        }
        OpenEditorImage(path, "History");
    }

    private void OpenImage()
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open image in Snipit",
            Filter = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff",
        };
        if (picker.ShowDialog() == true)
            OpenEditorImage(picker.FileName, "Opened image");
    }

    private void CombineImagesToPdf()
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Combine images into a PDF",
            Filter = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.tga",
            Multiselect = true,
        };
        if (picker.ShowDialog() != true || picker.FileNames.Length == 0) return;
        try
        {
            var pages = new List<PdfWriter.Page>();
            foreach (string file in picker.FileNames)
            {
                try
                {
                    var img = LoadImage(file);
                    pages.Add(Exporter.ToPdfPage(img));
                }
                catch (Exception ex)
                {
                    Log.Warn($"Skipped {Path.GetFileName(file)}: {ex.Message}");
                }
            }
            if (pages.Count == 0)
            {
                Notify("Snipit", "None of the chosen images could be read.", null);
                return;
            }
            string path = Exporter.SavePdf(pages, _prefs, "Snipit images");
            Notify("PDF created", $"{pages.Count} image(s) in {path}", path);
        }
        catch (Exception ex)
        {
            Notify("PDF failed", ex.Message, null);
            Log.Warn("Batch PDF failed: " + ex.Message);
        }
    }

    private static BitmapImage LoadImage(string path)
    {
        var img = new BitmapImage();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = fs;
            img.EndInit();
        }
        img.Freeze();
        return img;
    }

    private void OpenEditorImage(string path, string mode)
    {
        try
        {
            var img = LoadImage(path);
            var cap = new CaptureResult(img, new RectPx(0, 0, img.PixelWidth, img.PixelHeight), false,
                img.PixelWidth * (double)img.PixelHeight / 1_000_000, 1);
            var win = new EditorWindow(cap, new CaptureMeta(mode), 1, 0, _prefs, SavePrefs, Notify);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            Log.Error("Could not open " + path, ex);
            Notify("Snipit", "Could not open the image: " + ex.Message, null);
        }
    }

    private void ShowSettings()
    {
        if (_settings is not null) { _settings.Activate(); return; }
        _settings = new SettingsWindow(_prefs.Sanitize(), Apply, msg => Notify("Snipit", msg, null));
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
    }

    private void ShowRecorder()
    {
        if (_recorderWindow is not null) { _recorderWindow.Activate(); return; }
        _recorderWindow = new RecorderWindow(MonitorEnumerator.Refresh(), _prefs,
            StartRecordingAsync, StopRecordingAsync, paused => _recorder?.SetPaused(paused), RecorderState,
            ScheduleRecording, CancelSchedule, () => _schedReq is not null,
            () => _router.PickRegionAsync(),
            r => { _prefs.RecordingRegion = new[] { r.X, r.Y, r.Width, r.Height }; SavePrefs(); });
        _recorderWindow.Closed += (_, _) => _recorderWindow = null;
        _recorderWindow.Show();
    }

    /// <summary>Starts the recorder; returns an error line for the window, or null on success.</summary>
    private async Task<string?> StartRecordingAsync(RecordRequest req)
    {
        if (_recorder is not null) return "A recording is already running.";
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            return "Recording needs Windows 10 version 2004 (build 19041) or later.";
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
        string path = Path.Combine(Exporter.OutputFolder(_prefs),
            req.Gif ? RecordingPlan.GifFileName(DateTime.Now) : RecordingPlan.FileName(DateTime.Now));
        IRecording? rec = req.Gif
            ? await GifRecorder.StartAsync(target, path, req.Fps, crop,
                new WebcamOptions(req.Webcam, req.WebcamCorner, req.WebcamMirror, req.WebcamRound), req.MaxMinutes * 60, req.MaxMb * 1_000_000L, req.SizeName)
            : await ScreenRecorder.StartAsync(target, path, req.Fps, crop, new AudioOptions(req.SystemAudio, req.Mic), req.Quality,
                new WebcamOptions(req.Webcam, req.WebcamCorner, req.WebcamMirror, req.WebcamRound), req.MaxMinutes * 60, req.MaxMb * 1_000_000L, req.SizeName);
        if (rec is null) return "Recording could not start (capture or encoder unavailable).";
        rec.LimitReached += OnRecordingLimit;
        _recorder = rec; _recordPath = path;
        _prefs.RecordingFps = RecordingPlan.ClampFps(req.Fps);
        _prefs.RecordSystemAudio = req.SystemAudio; _prefs.RecordMic = req.Mic;
        _prefs.RecordingQualityName = RecordingQuality.Sanitize(req.Quality);
        _prefs.RecordingSizeName = RecordingSize.Sanitize(req.SizeName);
        _prefs.RecordWebcam = req.Webcam; _prefs.WebcamCorner = PipLayout.ParseCorner(req.WebcamCorner).ToString();
        _prefs.WebcamMirrored = req.WebcamMirror; _prefs.WebcamRound = req.WebcamRound;
        _prefs.RecordMaxMinutes = Math.Clamp(req.MaxMinutes, 0, 1440); _prefs.RecordMaxMb = Math.Clamp(req.MaxMb, 0, 102400); SavePrefs();
        Log.Info($"Recording started: {path}");
        return null;
    }

    private void OnRecordingLimit()
    {
        _ = Application.Current.Dispatcher.InvokeAsync(async () =>
        {
            string? path = _recordPath;
            await StopRecordingAsync();
            Notify("Recording stopped", "A recording limit was reached.", path);
        });
    }

    /// <summary>Arms a one-shot scheduled recording; returns an error line for the window, or null on success.</summary>
    private string? ScheduleRecording(RecordRequest req, string atText, string durText)
    {
        if (_recorder is not null) return "A recording is already running.";
        if (_schedReq is not null) return "A scheduled recording is already armed — cancel it first.";
        if (!TimeSpan.TryParse(atText, out var at) || at < TimeSpan.Zero || at >= TimeSpan.FromDays(1))
            return "Start time must be HH:MM (24-hour).";
        if (!int.TryParse(durText, out int dur) || dur is < 0 or > 600)
            return "Duration must be 0 to 600 minutes (0 = until you stop it).";
        var now = DateTime.Now;
        var start = now.Date + at;
        if (start <= now.AddSeconds(5)) start = start.AddDays(1);
        _schedReq = req; _schedStart = start; _schedStop = null; _schedStarted = false; _schedDurationMinutes = dur;
        _schedTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _schedTimer.Tick += OnScheduleTick;
        _schedTimer.Start();
        Log.Info($"Recording scheduled for {start:yyyy-MM-dd HH:mm} ({dur} min)");
        return null;
    }

    private void CancelSchedule()
    {
        _schedTimer?.Stop(); _schedTimer = null;
        _schedReq = null; _schedStop = null; _schedStarted = false;
    }

    private async void OnScheduleTick(object? sender, EventArgs e)
    {
        if (_schedReq is null) { CancelSchedule(); return; }
        var now = DateTime.Now;
        if (!_schedStarted && now >= _schedStart)
        {
            _schedStarted = true;
            var req = _schedReq;
            string? err = await StartRecordingAsync(req);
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

    private void CancelScheduleKeepRecording()
    {
        _schedTimer?.Stop(); _schedTimer = null;
        _schedReq = null; _schedStop = null; _schedStarted = false;
    }

    private (bool Recording, string? Path, TimeSpan Elapsed, bool Paused) RecorderState()
    {
        if (_recorder is null) return (false, _recordPath, TimeSpan.Zero, false);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return (true, _recordPath, TimeSpan.Zero, false);
        return (true, _recordPath, _recorder.Elapsed, _recorder.IsPaused);
    }

    private async Task StopRecordingAsync()
    {
        var rec = _recorder;
        if (rec is null) return;
        _recorder = null;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return; // unreachable: a recorder can only exist on 19041+
        string path = rec.OutputPath;
        try { await rec.StopAsync(); }
        catch (Exception ex)
        {
            Log.Error("Stopping the recording failed", ex);
            rec.Dispose();
            Notify("Recording problem", "Stopping the recording failed. Check " + path + " and the log.", File.Exists(path) ? path : null);
            return;
        }
        string? warning = rec.Warning;
        rec.Dispose();
        if (warning is not null) Notify("Recording saved with a problem", warning, File.Exists(path) ? path : null);
        else Notify("Recording saved", Path.GetFileName(path), path);
        WorkflowRunner.MaybeRun(_prefs, "Recording", path, Notify);
    }

    private void GivePrintScreenBack()
    {
        _hotkeys.UnregisterPrintScreen();
        try
        {
            if (PrintScreenKey.Restore(_prefs)) SavePrefs();
            Notify("Snipit", "Print Screen is back with Windows. Snipit takes it again next time it starts.", null);
        }
        catch (Exception ex)
        {
            Log.Error("Could not give Print Screen back", ex);
            Notify("Snipit", "Could not change the Print Screen switch. See the log.", null);
        }
    }

    private void HideTrayIcon()
    {
        _tray.Visible = false;
        _prefs.ShowTrayIcon = false;
        SavePrefs();
    }

    private void RestoreTrayIcon()
    {
        _tray.Visible = true;
        if (!_prefs.ShowTrayIcon) { _prefs.ShowTrayIcon = true; SavePrefs(); }
    }

    /// <summary>
    /// Persists the saved preferences. There is nothing left to conflict: the
    /// hotkeys are gone (Print Screen is unconditional and owned by startup/exit),
    /// so a save can no longer fail partway the way the old hotkey registration did
    /// (owner field report, 2026-11-13: a hotkey owned by another program silently
    /// ate every Settings save). Returns null — no warning path remains.
    /// </summary>
    private string? Apply(Preferences p)
    {
        // The tray can change Quick Mode while the Settings window is open.
        p.QuickMode = _prefs.QuickMode;
        _prefs = p.Sanitize();
        _prefs.WorkflowsLocked = false;
        WorkflowTrust.Approve(_prefs, TrustKey.Get());   // the user just reviewed and saved these settings
        _router.Prefs = _prefs;
        SavePrefs();
        return null;
    }

    // ---- interval capture ----------------------------------------------------------------------

    private async Task ToggleIntervalAsync()
    {
        if (_interval is not null) { _interval.Cancel(); return; }
        if (_router.IsBusy) { Notify("Snipit", "Finish the current capture first.", null); return; }

        var prefs = _prefs;
        int seconds = IntervalPlan.SanitizeSeconds(prefs.IntervalSeconds);
        var target = IntervalCapture.ResolveStartTarget(FullScreenTarget.Parse(prefs.FullScreenTarget));
        string folder = Path.Combine(Exporter.OutputFolder(prefs), IntervalPlan.FolderName(DateTime.Now));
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
                            var cap = IntervalCapture.CaptureBitmap(prefs, target);
                            if (!gif.Add(cap, GifPlan.DelayHundredths(seconds)))
                                throw new InvalidOperationException("Frame size changed during the run (display layout changed).");
                        }
                        else if (apng is not null)
                        {
                            var cap = IntervalCapture.CaptureBitmap(prefs, target);
                            if (!apng.Add(cap, GifPlan.DelayHundredths(seconds)))
                                throw new InvalidOperationException("Frame size changed during the run (display layout changed).");
                        }
                        else IntervalCapture.CaptureOnce(prefs, target, folder, shots + 1);
                        shots++; failures = 0;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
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
            Notify("Interval capture finished",
                   animPath is not null ? $"{shots} frame(s) animated in {animPath}" : $"{shots} frame(s) in {folder}",
                   animPath ?? folder);
        }
    }

    private void SavePrefs()
    {
        try
        {
            if (!_prefs.WorkflowsLocked) WorkflowTrust.Approve(_prefs, TrustKey.Get());   // while locked the old hash stays, so the file keeps reading as changed
            PrefsStore.Save(AppPaths.PrefsPath, _prefs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Could not save settings", ex); }
    }

    private void Notify(string title, string text, string? path)
    {
        _lastPath = path ?? _lastPath;
        Log.Info($"{title}: {text}");
        if (!_prefs.ShowToasts) return;
        _tray.ShowBalloonTip(3000, title, text, WinForms.ToolTipIcon.Info);
    }

    private void OpenLastFolder()
    {
        if (_lastPath is null) return;
        if (File.Exists(_lastPath)) Process.Start("explorer.exe", $"/select,\"{_lastPath}\"");
        else OpenFolder(Exporter.OutputFolder(_prefs));
    }

    private static void OpenFolder(string dir)
    {
        try { Directory.CreateDirectory(dir); Process.Start("explorer.exe", $"\"{dir}\""); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Could not open " + dir + ": " + ex.Message); }
    }

    public void Dispose()
    {
        _captureLauncher?.Close();
        _schedTimer?.Stop();
        if (_recorder is not null && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            try { _recorder.StopAsync().GetAwaiter().GetResult(); } catch (Exception ex) { Log.Error("Stopping the recording on exit failed", ex); }
            _recorder.Dispose(); _recorder = null;
        }
        _interval?.Cancel();
        _showWait.Unregister(null);
        _showSignal.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _hotkeys.Dispose();
        // Give Print Screen back (owner direction, 2026-11-13): restore the Windows
        // switch to the state recorded before the override, and clear the record so
        // the next start records fresh. A crash skips this — the record survives, so
        // the next clean exit still restores the true original state.
        try { if (PrintScreenKey.Restore(_prefs)) SavePrefs(); }
        catch (Exception ex) { Log.Error("Could not restore the Print Screen switch on exit", ex); }
        _uia.Dispose();
        Log.Info("Snipit stopped");
    }
}
