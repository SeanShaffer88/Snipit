using System.Security.Cryptography;
using System.Windows;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

public static class Program
{
    // Share the instance guard and show event with pre-rename builds so only one app owns Print Screen.
    private const string MutexName = @"Local\7C1D5E2A-3B84-4F0A-9E61-2A5B8D0C4F13-SharpSnip";
    /// <summary>A second launch sets this event; the running instance answers by restoring its tray icon and opening Settings.</summary>
    internal const string ShowEventName = @"Local\7C1D5E2A-3B84-4F0A-9E61-2A5B8D0C4F13-SharpSnipShow";
    private static string Usage =>
@"Snipit " + Version + @"
  Snipit.exe                         start in the tray
  Snipit.exe --list-monitors           list monitor numbers and bounds as JSON (no capture)
  Snipit.exe --schedule-still           open the one-shot capture window; it does not schedule on launch
  Snipit.exe --measure                 open the ruler and print the chosen area in physical pixels as JSON
  Snipit.exe --list-captures           list saved captures and tags as JSON (no capture or text scan)
  Snipit.exe --new-whiteboard FILE.snipit [--size WIDTHxHEIGHT]
                                      create a blank editable project; never replaces an existing file
  Snipit.exe --fullscreen [options]  one-shot capture, then exit
      --all            capture every monitor (default: monitor under the cursor)
      --monitor N      capture monitor N (see --list-monitors)
      --delay N        wait N seconds first (0, 3, 5 or 10)
      --out FILE       save to FILE (.png, .jpg, .bmp, .gif, .tif or .pdf); otherwise the output folder is used
      --no-clipboard   do not touch the clipboard
  Snipit.exe --interval N --count M [--all | --monitor K] [--out DIR]
                                        M frames, one every N seconds, into DIR (default: new Interval-... folder)
                                        In GIF format the frames become one looping animation.gif instead
  Snipit.exe --record N [--monitor K] [--fps F] [--quality Q] [--size S] [--region X,Y,W,H] [--mic] [--no-audio] [--webcam] [--webcam-corner C] [--gif] [--software-encoder] [--max-mb M] [--at HH:MM] [--out FILE]
                                        record monitor K (default: primary) for N seconds to an MP4
                                        --region records only that rectangle of the monitor (offsets in pixels)
                                        system sound is recorded by default; --mic adds the microphone, --no-audio mutes both
                                        --webcam overlays the default camera in a corner (default BottomRight)
                                        --gif records an animated GIF instead (silent, max 20 fps)
                                        --software-encoder uses software MP4 encoding for this recording (not GIF)
                                        --max-mb stops early at that file size; --at waits until the given time to start
                                        (default: a timestamped recording-....mp4 in the output folder)
  Snipit.exe --run-workflow NAME --file PATH
                                        run a named workflow (Settings) on an existing file
  Snipit.exe --export PRESET --file PATH [--out PATH]
                                        convert a recording/GIF with the bundled FFmpeg
                                        (presets: webm, av1, h264, mkv, gifhq, mp3, m4a)
  Snipit.exe --restore-printscreen   hand the Print Screen key back to Windows (after a crash or before uninstall)
  Snipit.exe --trust-key-check       print a hash of the workflow trust key (proves the DPAPI store round-trips)
  Snipit.exe --crash-test            crash on purpose (checks the crash dump and the Print Screen restore)
  Snipit.exe --crash-test-gui        crash inside a running GUI session (checks the dump and the restore from a live session)
  Snipit.exe --editor-test FILE      start in the tray and open FILE in the editor (checks the editor's automation surface)
  Snipit.exe --library-test          open only the capture library without taking the Print Screen key (test hook)
  Snipit.exe --text-test X,Y,W,H     read the text in that screen rectangle with the OCR engine from Settings, copy it to the clipboard, and print the engine line (checks the OCR path end to end)
  Snipit.exe --clean                 delete settings and logs, then exit
  Snipit.exe --verbose               start with debug logging
  Snipit.exe --version | --help";

    /// <summary>Single source of truth is &lt;Version&gt; in Directory.Build.props; MSBuild stamps it into the assembly.</summary>
    private static readonly string Version =
        (typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    private static long _lastUiErrorTick;
    /// <summary>Raised (at most once a minute) when the UI thread hit an exception that was contained. AppHost shows a tray notice.</summary>
    internal static event Action<string>? UiErrorReported;

    [STAThread]
    public static int Main(string[] args)
    {
        // An optional MSI success launch must never activate an existing app, even if
        // another installed or portable copy wins the shared instance gate.
        bool postInstall = args is ["--post-install"];
        if (CliArgs.Has(args, "--post-install"))
        {
            if (!postInstall) return Print("Use --post-install by itself.", 2);
            if (!MsiLaunch.CanStart()) return 0;
        }

        long startTick = Environment.TickCount64;
        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DpiPerMonitorV2); // no-op when the manifest already did it
        bool Has(string flag) => CliArgs.Has(args, flag);
        if (Has("--verbose")) Log.Verbose = true;

        // Discovery never loads settings, writes logs, or runs another command.
        if (Has("--list-monitors"))
            return args.Length == 1 ? ListMonitors() : Print("Use --list-monitors by itself.", 2);
        if (Has("--list-captures"))
            return args.Length == 1 ? ListCaptures() : Print("Use --list-captures by itself.", 2);
        if (Has("--library-test"))
        {
            if (args.Length != 1) return Print("Use --library-test by itself.", 2);
            var prefs = AppPaths.ReadPreferences();
            var proofApp = new Application();
            return proofApp.Run(new CaptureLibraryWindow(CaptureLibrary.Local(), Exporter.OutputFolder(prefs), _ => { }, () => { }));
        }
        if (Has("--schedule-still"))
            return args.Length == 1 ? ScheduleStill() : Print("Use --schedule-still by itself.", 2);
        if (Has("--measure"))
            return args.Length == 1 ? MeasureArea() : Print("Use --measure by itself.", 2);
        if (Has("--new-whiteboard")) return NewWhiteboard(args);
        if (Has("--help") || Has("-h") || Has("/?")) return Print(Usage, 0);
        if (Has("--version")) return Print("Snipit " + Version, 0);
        if (Has("--clean")) return Clean();
        if (Has("--prepare-msi-removal"))
        {
            if (args.Length != 1) return Print("Use --prepare-msi-removal by itself.", 2);
            var result = MsiRemoval.Prepare(MutexName);
            return Print(result.Message, result.Exit);
        }
        if (Has("--restore-printscreen"))
            return Print(PrintScreenKey.RestoreFromFile()
                ? "Print Screen handed back to Windows."
                : "Nothing to restore (Snipit has no override recorded).", 0);
        if (Has("--trust-key-check"))
        {
            // Prints only a hash of the key, never the key. Two separate runs print
            // the same hash only when the second process unwrapped what the first
            // one stored, so CI can prove the DPAPI round-trip end to end. A corrupt
            // store fails closed inside TrustKey (a fresh key for the run, so a
            // different hash) instead of crashing.
            string hash = Convert.ToHexString(SHA256.HashData(TrustKey.Get()));
            return Print("trust-key-hash=" + hash, 0);
        }
        if (Has("--record")) return RecordCli(args);
        if (Has("--run-workflow")) return RunWorkflowCli(args);
        if (Has("--export")) return ExportCli(args);
        if (Has("--interval")) return IntervalCli(args);
        if (Has("--fullscreen")) return OneShot(args);
        if (Has("--text-test")) return TextTest(args);
        string? editorTest = CliArgs.Value(args, "--editor-test");
        if (Has("--editor-test") && (editorTest is null || args.Length != 2))
            return Print("Usage: Snipit.exe --editor-test FILE", 2);
        if (args.Length > 0 && !postInstall && editorTest is null && !(args.Length == 1 && (Has("--verbose") || Has("--crash-test") || Has("--crash-test-gui"))))
            return Print("Unknown command. Run Snipit.exe --help for usage.", 2);

        Mutex instance;
        bool first;
        try { instance = new Mutex(true, MutexName, out first); }
        catch (Exception ex) when (postInstall && ex is UnauthorizedAccessException or IOException)
        { return 0; }
        using var mutex = instance;
        if (!first)
        {
            // Already running: ask it to show itself (its tray icon may be hidden) and open Settings.
            if (!postInstall && EventWaitHandle.TryOpenExisting(ShowEventName, out var ev)) { ev.Set(); ev.Dispose(); }
            return 0;
        }

        // Safety nets: the Print Screen override must never outlive the process. A clean exit restores it in
        // AppHost.Dispose; these cover crashes, logoff and termination paths that skip it. All are idempotent.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => PrintScreenKey.RestoreFromFile();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled exception (process is ending)", e.ExceptionObject as Exception);
            CrashDump.WriteLocalDump();
            PrintScreenKey.RestoreFromFile();
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Unobserved task exception", e.Exception); e.SetObserved(); };

        // CI proof hook: die the way a real crash dies, with the safety nets above
        // already registered, so the dump write and the Print Screen restore run
        // end to end. No normal path passes this flag.
        if (Has("--crash-test")) throw new InvalidOperationException("Deliberate crash from --crash-test.");

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            e.Handled = true; // never show a crash dialog; the session cleans itself up in finally blocks
            // Do not hide it either: tell the user once a minute that something failed and where the log is.
            long now = Environment.TickCount64;
            if (now - _lastUiErrorTick >= 60_000 || _lastUiErrorTick == 0)
            {
                _lastUiErrorTick = now;
                try { UiErrorReported?.Invoke(e.Exception.Message); } catch (Exception ex) { Log.Error("UI error notice failed", ex); }
            }
        };
        using var host = new AppHost();
        // One measured line per launch — the baseline the quality notes point at.
        try { Log.Info(LaunchRecord.Format(Environment.TickCount64 - startTick, System.Diagnostics.Process.GetCurrentProcess().WorkingSet64)); }
        catch (Exception ex) { Log.Error("Launch record failed", ex); }
        // CI proof hook: crash from a worker thread while the GUI session is
        // live — host up, Print Screen override held, dispatcher about to
        // run — so the dump write and the restore run against a real
        // session, not a bare process. No normal path passes this flag.
        if (Has("--crash-test-gui"))
        {
            var crashThread = new Thread(() =>
            {
                Thread.Sleep(2000);
                throw new InvalidOperationException("Deliberate crash from --crash-test-gui.");
            });
            crashThread.Start();
        }
        // CI proof hook: open the editor on a file once the GUI session is
        // live, the same path the capture history takes, so a proof can read
        // the real editor window through UI Automation. No normal path passes
        // this flag.
        if (editorTest is not null)
        {
            string editorPath = Path.GetFullPath(editorTest);
            app.Dispatcher.BeginInvoke(() => host.OpenEditorImage(editorPath, "Editor test"));
        }
        return app.Run();
    }

    private static int ScheduleStill()
    {
        try
        {
            var prefs = AppPaths.ReadPreferences();
            var app = new Application();
            return app.Run(new ScheduledStillWindow(() => prefs, () => true, ConfigureCliOcr));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { return Print("Could not open the schedule window: " + ex.Message, 1); }
    }

    private static int MeasureArea()
    {
        try
        {
            using var uia = new UiaWorker();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var prefs = AppPaths.ReadPreferences();
            RectPx? measured = null;
            string? error = null;
            var router = new ModeRouter(prefs, uia, (_, detail, _) => error = detail, () => { });
            app.Startup += async (_, _) =>
            {
                try { await router.RunSessionAsync(measured: rect => measured = rect); }
                catch (Exception ex) { error = ex.Message; }
                finally { app.Shutdown(); }
            };
            app.Run();
            if (error is not null) return Print(error, 1);
            if (measured is not { } box) return Print("Measurement cancelled.", 1);
            return Print(System.Text.Json.JsonSerializer.Serialize(new
                { x = box.X, y = box.Y, width = box.Width, height = box.Height }), 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { return Print("Could not open the ruler: " + ex.Message, 1); }
    }

    private static int ListCaptures()
    {
        try
        {
            var prefs = AppPaths.ReadPreferences();
            var items = CaptureLibrary.Local().List(Exporter.OutputFolder(prefs));
            return Print(System.Text.Json.JsonSerializer.Serialize(new { captures = items.Select(entry => new
                { path = entry.Path, savedAt = entry.SavedAt, type = entry.Kind.ToString().ToLowerInvariant(), tags = entry.Tags }) }), 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        { return Print("Could not read the capture library: " + ex.Message, 1); }
    }

    private static int NewWhiteboard(string[] args)
    {
        if (args.Length is not (2 or 4) || !string.Equals(args[0], "--new-whiteboard", StringComparison.OrdinalIgnoreCase)
            || args.Length == 4 && !string.Equals(args[2], "--size", StringComparison.OrdinalIgnoreCase)
            || !Path.GetExtension(args[1]).Equals(EditorDocument.Extension, StringComparison.OrdinalIgnoreCase))
            return Print("Usage: Snipit.exe --new-whiteboard FILE.snipit [--size WIDTHxHEIGHT]", 2);
        int width = 1280, height = 720;
        if (args.Length == 4)
        {
            string[] parts = args[3].ToLowerInvariant().Split('x');
            if (parts.Length != 2 || !int.TryParse(parts[0], out width) || !int.TryParse(parts[1], out height))
                return Print("Use width x height in pixels, for example --size 1280x720.", 2);
        }
        try
        {
            string path = Path.GetFullPath(args[1]);
            if (File.Exists(path)) return Print("The project file already exists. Choose a new file name.", 1);
            var board = EditorDocument.CreateWhiteboard(width, height);
            EditorDocument.Save(path, board, [], 1, overwrite: false);
            return Print(path, 0);
        }
        catch (ArgumentException ex) { return Print(ex.Message, 2); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return Print("Could not save the whiteboard: " + ex.Message, 1); }
    }

    private static int ExportCli(string[] args)
    {
        string? Value(string flag) => CliArgs.Value(args, flag);
        string? presetName = Value("--export");
        string? file = Value("--file");
        if (presetName is null || file is null) return Print("Usage: Snipit.exe --export PRESET --file PATH [--out PATH]", 2);
        if (!File.Exists(file)) return Print("No such file: " + file, 2);
        var preset = FfmpegPlan.Find(presetName);
        if (preset is null) return Print("--export must be one of: " + string.Join(", ", FfmpegPlan.Presets.Select(p => p.Name)) + ".", 2);
        var prefs = LoadPrefsChecked();
        string? ffmpeg = FfmpegLocator.Find(prefs);
        if (ffmpeg is null) return Print("FFmpeg not found (no bundled copy, no override in Settings).", 1);
        string output = Value("--out") ?? OutputNaming.UniquePath(FfmpegPlan.DefaultOutputPath(preset, Path.GetFullPath(file)), File.Exists);
        if (!FfmpegPlan.TryBuildArgs(preset.Name, Path.GetFullPath(file), output, out var ffArgs)) return Print("Unknown preset.", 2);
        var (exit, tail) = FfmpegExport.RunAsync(ffmpeg, ffArgs).GetAwaiter().GetResult();
        if (exit == 0 && File.Exists(output)) return Print(output, 0);
        return Print($"FFmpeg failed (exit {exit}). Last log lines:\n{tail}", 1);
    }

    private static int RunWorkflowCli(string[] args)
    {
        string? Value(string flag) => CliArgs.Value(args, flag);
        string? name = Value("--run-workflow");
        string? file = Value("--file");
        if (name is null || file is null) return Print("Usage: Snipit.exe --run-workflow NAME --file PATH", 2);
        if (!File.Exists(file)) return Print("No such file: " + file, 2);
        var prefs = LoadPrefsChecked();
        var def = WorkflowPlan.Find(prefs.Workflows, name);
        if (def is null) return Print("No workflow named '" + name + "'.", 2);
        var (done, error, working) = WorkflowRunner.Run(def, Path.GetFullPath(file), prefs);
        if (error is not null) return Print($"Workflow '{def.Name}' stopped after {done} step(s): {error}", 3);
        return Print($"Workflow '{def.Name}' finished: {done} step(s). Result: {working}", 0);
    }

    private static int ListMonitors()
    {
        return Print(MonitorListJson.Serialize(MonitorEnumerator.Refresh(log: false)), 0);
    }

    private static int OneShot(string[] args)
    {
        string? Value(string flag) => CliArgs.Value(args, flag);
        bool all = CliArgs.Has(args, "--all");
        int monitorArg = 0;
        if (CliArgs.Has(args, "--monitor") && (!int.TryParse(Value("--monitor"), out monitorArg) || monitorArg < 1))
            return Print("--monitor needs a positive monitor number. Run --list-monitors to see numbers.", 2);
        if (all && monitorArg > 0)
            return Print("Choose either --all or --monitor, not both.", 2);
        bool noClip = CliArgs.Has(args, "--no-clipboard");
        int delay = 0;
        if (Value("--delay") is { } d && (!int.TryParse(d, out delay) || DelayCycle.Sanitize(delay) != delay))
            return Print("--delay must be 0, 3, 5 or 10.", 2);

        try
        {
            var (cx, cy) = MonitorEnumerator.CursorPos();
            var target = all ? FullScreenTarget.All : monitorArg > 0 ? FullScreenTarget.Monitor(monitorArg) : FullScreenTarget.Current;
            if (delay > 0) { Console.Error.WriteLine($"Capturing in {delay} s…"); Thread.Sleep(delay * 1000); } // CLI has no UI to cancel; Ctrl+C ends it
            var monitors = MonitorEnumerator.Refresh(log: false);
            if (VirtualDesktop.ResolveTarget(target, monitors, cx, cy) is not { IsEmpty: false } rect)
                return Print(monitorArg > 0 ? $"Monitor {monitorArg} not found; nothing was captured." : "No monitors found.", 2);
            var prefs = AppPaths.LoadPreferences(out _);
            var cap = CaptureEngine.Capture(rect, monitors, prefs.MatteArgb);
            ConfigureCliOcr(prefs);
            var (image, text, note) = Task.Run(() => ModeRouter.ApplyCapturePostProcessAsync(
                cap.Image, prefs, allowTextClipboard: !noClip)).GetAwaiter().GetResult();
            if (image is null) return Print(note ?? "The capture was not saved.", 1);
            if (note is not null) Console.Error.WriteLine(note);
            if (!noClip) ClipboardWriter.SetImage(image, text);
            string path = Exporter.Save(image, prefs, Value("--out"));
            return Print(path, 0);
        }
        catch (Exception ex)
        {
            Log.Error("One-shot capture failed", ex);
            return Print("Capture failed: " + ex.Message, 1);
        }
    }

    /// <summary>
    /// The OCR proof hook, in the style of --trust-key-check: one headless
    /// read of a screen rectangle through the same capture, routed OCR and
    /// clipboard path as Text mode. The engine comes from Settings, so a
    /// proof can pick LensText (or a broken LensText) by writing the
    /// settings file first. Prints the engine line and the notice line;
    /// exit 0 only when text was read and copied.
    /// </summary>
    private static int TextTest(string[] args)
    {
        string? spec = CliArgs.Value(args, "--text-test");
        var parts = spec?.Split(',') ?? Array.Empty<string>();
        if (parts.Length != 4 || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y)
            || !int.TryParse(parts[2], out int w) || !int.TryParse(parts[3], out int h) || w < 16 || h < 16)
            return Print("--text-test must be X,Y,W,H in physical pixels (at least 16x16).", 2);

        try
        {
            var prefs = AppPaths.LoadPreferences(out _);
            ConfigureCliOcr(prefs);
            var monitors = MonitorEnumerator.Refresh(log: false);
            var rect = new RectPx(x, y, w, h).Intersect(VirtualDesktop.Union(monitors));
            if (rect.IsEmpty) return Print("The rectangle is off screen.", 2);
            var cap = CaptureEngine.Capture(rect, monitors, prefs.MatteArgb);
            // The picker's prescan reads on a worker thread the same way; the hook does the same.
            var outcome = Task.Run(() => OcrService.RecognizeRoutedAsync(cap.Image)).GetAwaiter().GetResult();
            var words = outcome.Attempt.Words;
            if (words is null || outcome.Used is null)
                return Print("Text read failed: " + (outcome.Attempt.Error ?? "no engine could read the rectangle."), 1);
            string text = OcrText.Assemble(words);
            if (text.Length == 0) return Print("Text read found no text in the rectangle.", 1);
            if (!ClipboardWriter.SetText(text)) return Print("Text was read but the clipboard write failed.", 1);
            Print("engine=" + OcrEngineChoice.Display(outcome.Used.Value), 0);
            Print("notice=" + OcrNotice.ForOutcome(outcome), 0);
            return Print("text=" + text.Replace("\n", "\\n"), 0);
        }
        catch (Exception ex)
        {
            Log.Error("Text test failed", ex);
            return Print("Text test failed: " + ex.Message, 1);
        }
        finally { OcrService.ReleaseEngine(); }
    }

    private static int RecordCli(string[] args)
    {
        string? Value(string flag) => CliArgs.Value(args, flag);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            return Print("Recording needs Windows 10 version 2004 (build 19041) or later.", 2);
        if (!int.TryParse(Value("--record"), out int secs) || secs is < 1 or > RecordingPlan.MaxSeconds)
            return Print($"--record must be 1 to {RecordingPlan.MaxSeconds} seconds.", 2);
        bool gif = CliArgs.Has(args, "--gif");
        bool software = CliArgs.Has(args, RecordingEncoder.SoftwareFlag);
        if (RecordingEncoder.CliError(gif, software) is { } encoderError) return Print(encoderError, 2);
        int mon = 0;
        if (Value("--monitor") is { } mv && (!int.TryParse(mv, out mon) || mon is < 1 or > 9)) return Print("--monitor must be 1 to 9.", 2);
        int fps = RecordingPlan.DefaultFps;
        if (Value("--fps") is { } fv && (!int.TryParse(fv, out fps) || fps is < RecordingPlan.MinFps or > RecordingPlan.MaxFps))
            return Print($"--fps must be {RecordingPlan.MinFps} to {RecordingPlan.MaxFps}.", 2);
        string quality = RecordingQuality.Default;
        if (Value("--quality") is { } qv)
        {
            if (Array.IndexOf(RecordingQuality.All, qv) < 0)
                return Print("--quality must be Low, Medium, High or Ultra.", 2);
            quality = qv;
        }
        long maxBytes = 0;
        if (Value("--max-mb") is { } mbv)
        {
            if (!int.TryParse(mbv, out int mb) || mb is < 0 or > 102400)
                return Print("--max-mb must be 0 to 102400.", 2);
            maxBytes = mb * 1_000_000L;
        }
        if (Value("--at") is { } atv)
        {
            if (!TimeSpan.TryParse(atv, out var at) || at < TimeSpan.Zero || at >= TimeSpan.FromDays(1))
                return Print("--at must be HH:MM (24-hour).", 2);
            var now = DateTime.Now;
            var start = now.Date + at;
            if (start <= now.AddSeconds(5)) start = start.AddDays(1);
            Console.Error.WriteLine($"Waiting until {start:yyyy-MM-dd HH:mm} to record...");
            while (DateTime.Now < start) Thread.Sleep(1000);
        }
        RectPx? crop = null;
        if (Value("--region") is { } rv)
        {
            var parts = rv.Split(',');
            if (parts.Length != 4 || !int.TryParse(parts[0], out int rx) || !int.TryParse(parts[1], out int ry)
                || !int.TryParse(parts[2], out int rw) || !int.TryParse(parts[3], out int rh) || rw < 16 || rh < 16)
                return Print("--region must be X,Y,W,H (offsets inside the monitor, at least 16x16).", 2);
            crop = new RectPx(rx, ry, rw, rh);
        }
        try
        {
            var prefs = AppPaths.LoadPreferences(out _);
            var monitors = MonitorEnumerator.Refresh();
            var monitor = mon > 0 ? VirtualDesktop.ByIndex(monitors, mon)
                : monitors.FirstOrDefault(m => m.IsPrimary) ?? (monitors.Count > 0 ? monitors[0] : null);
            if (monitor is null) return Print(mon > 0 ? $"Monitor {mon} not found." : "No monitors found.", 2);

            DateTime time = DateTime.Now;
            string path = Value("--out") ?? Exporter.AutomaticPath(prefs,
                gif ? RecordingPlan.GifFileName(time) : RecordingPlan.FileName(time), time);
            path = Path.GetFullPath(path);
            var audio = new AudioOptions(System: !CliArgs.Has(args, "--no-audio"),
                                         Mic: CliArgs.Has(args, "--mic"));
            string corner = "BottomRight";
            if (Value("--webcam-corner") is { } cv)
            {
                if (!Enum.TryParse<PipCorner>(cv, ignoreCase: true, out _))
                    return Print("--webcam-corner must be BottomRight, BottomLeft, TopRight or TopLeft.", 2);
                corner = cv;
            }
            var webcam = new WebcamOptions(CliArgs.Has(args, "--webcam"), corner);
            string sizeName = RecordingSize.Default;
            if (Value("--size") is { } sv)
            {
                if (Array.IndexOf(RecordingSize.All, sv) < 0)
                    return Print("--size must be Original, 1080p, 720p or 480p.", 2);
                sizeName = sv;
            }
            IRecording? rec = gif
                ? GifRecorder.StartAsync(monitor, path, fps, crop, webcam, 0, maxBytes, sizeName).GetAwaiter().GetResult()
                : ScreenRecorder.StartAsync(monitor, path, fps, crop, audio, quality, webcam, 0, maxBytes, sizeName,
                    requestedDuration: TimeSpan.FromSeconds(secs), softwareEncoding: software).GetAwaiter().GetResult();
            if (rec is null) return Print("Recording could not start (capture or encoder unavailable).", 1);
            using (rec)
            {
                Console.Error.WriteLine($"Recording monitor {monitor.Index} for {secs} s... Ctrl+C ends the process early.");
                Thread.Sleep(secs * 1000);
                rec.StopAsync().GetAwaiter().GetResult();
                if (rec.Warning is { } warning) Console.Error.WriteLine(warning);
            }
            if (Value("--out") is null) CaptureLibrary.TrackSaved(path, LibraryKind.Recording);
            return Print(path, 0);
        }
        catch (Exception ex)
        {
            Log.Error("Record CLI failed", ex);
            return Print("Recording failed: " + ex.Message, 1);
        }
    }

    private static void ConfigureCliOcr(Preferences prefs)
    {
        OcrService.RequestedEngine = OcrEngineChoice.Parse(prefs.OcrEngine);
        OcrService.LensTextFolder = prefs.LensTextFolder;
    }

    private static int IntervalCli(string[] args)
    {
        string? Value(string flag) => CliArgs.Value(args, flag);
        if (!int.TryParse(Value("--interval"), out int secs) || secs is < IntervalPlan.MinSeconds or > IntervalPlan.MaxSeconds)
            return Print($"--interval must be {IntervalPlan.MinSeconds} to {IntervalPlan.MaxSeconds} seconds.", 2);
        if (!int.TryParse(Value("--count"), out int count) || count is < 1 or > IntervalPlan.MaxShots)
            return Print($"--count is required and must be 1 to {IntervalPlan.MaxShots}.", 2);
        int mon = 0;
        if (Value("--monitor") is { } mv && (!int.TryParse(mv, out mon) || mon is < 1 or > 9)) return Print("--monitor must be 1 to 9.", 2);
        try
        {
            var prefs = AppPaths.LoadPreferences(out _);
            ConfigureCliOcr(prefs);
            bool automatic = Value("--out") is null;
            var requested = CliArgs.Has(args, "--all") ? FullScreenTarget.All : mon > 0 ? FullScreenTarget.Monitor(mon) : FullScreenTarget.Current;
            var target = IntervalCapture.ResolveStartTarget(requested);
            DateTime time = DateTime.Now;
            string folder = Value("--out") ?? Path.Combine(Exporter.DatedOutputFolder(prefs, time), IntervalPlan.FolderName(time));
            if (AnimationPlan.Kind(prefs.ImageFormat) == "gif")
            {
                // GIF format = one animated file for the whole run, frame delay = the interval.
                using var gif = new AnimatedGifSink(folder);
                for (int i = 1; i <= count; i++)
                {
                    var cap = IntervalCapture.CaptureBitmapAsync(prefs, target).GetAwaiter().GetResult();
                    if (!gif.Add(cap, GifPlan.DelayHundredths(secs)))
                        return Print("Interval capture failed: frame size changed during the run (display layout changed).", 1);
                    if (i < count) Thread.Sleep(secs * 1000);
                }
                gif.Dispose();
                if (automatic) CaptureLibrary.TrackSaved(gif.FinalPath, LibraryKind.Recording);
                return Print(gif.FinalPath, 0);
            }
            if (AnimationPlan.Kind(prefs.ImageFormat) == "apng")
            {
                // APNG format = one lossless animated file for the whole run.
                using var apng = new AnimatedApngSink(folder);
                for (int i = 1; i <= count; i++)
                {
                    var cap = IntervalCapture.CaptureBitmapAsync(prefs, target).GetAwaiter().GetResult();
                    if (!apng.Add(cap, GifPlan.DelayHundredths(secs)))
                        return Print("Interval capture failed: frame size changed during the run (display layout changed).", 1);
                    if (i < count) Thread.Sleep(secs * 1000);
                }
                apng.Dispose();
                if (automatic) CaptureLibrary.TrackSaved(apng.FinalPath, LibraryKind.Recording);
                return Print(apng.FinalPath, 0);
            }
            for (int i = 1; i <= count; i++)
            {
                Console.Out.WriteLine(IntervalCapture.CaptureOnceAsync(prefs, target, folder, i).GetAwaiter().GetResult());
                if (i < count) Thread.Sleep(secs * 1000); // the interval itself is the feature; Ctrl+C ends the run
            }
            if (automatic) CaptureLibrary.TrackSaved(folder, LibraryKind.Frames);
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Interval CLI failed", ex);
            return Print("Interval capture failed: " + ex.Message, 1);
        }
    }

    /// <summary>Loads settings for a CLI run; flags the lock when the launch-relevant settings changed outside the app.</summary>
    private static Preferences LoadPrefsChecked()
    {
        var prefs = AppPaths.LoadPreferences(out _);
        if (WorkflowTrust.IsTampered(prefs, TrustKey.Get())) { prefs.WorkflowsLocked = true; Log.Warn("Workflow settings changed outside Snipit; program-launching steps are blocked."); }
        return prefs;
    }

    private static int Clean()
    {
        // Leave no trace: if a run recorded the pre-override Print Screen state
        // (a graceful exit restores it itself; this covers a leftover record),
        // give the key back to Windows first.
        try
        {
            var prefs = AppPaths.LoadPreferences(out _);
            if (prefs.PrintScreenPriorRecorded) PrintScreenKey.Write(PrintScreenKey.Prior(prefs.PrintScreenSnippingPrior));
        }
        catch (Exception ex) { Log.Error("Print Screen restore during --clean failed", ex); }
        try
        {
            if (Directory.Exists(AppPaths.DataDir)) Directory.Delete(AppPaths.DataDir, true);
            return Print("Removed " + AppPaths.DataDir, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Print("Could not remove " + AppPaths.DataDir + ": " + ex.Message, 1);
        }
    }

    /// <summary>A WinExe has no console; borrow the parent's so CLI output is visible.</summary>
    private static int Print(string text, int code)
    {
        NativeMethods.AttachConsole(-1);
        (code == 0 ? Console.Out : Console.Error).WriteLine(text);
        return code;
    }
}
