using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;
using WinForms = System.Windows.Forms;

namespace Snipit;

/// <summary>Owns tray icon, hotkeys, preferences and the router for the process lifetime.</summary>
internal sealed partial class AppHost : IDisposable
{
    private readonly HotkeyManager _hotkeys = new();

    private readonly UiaWorker _uia = new();

    private readonly WinForms.NotifyIcon _tray;

    private readonly ModeRouter _router;

    private Preferences _prefs;

    private string? _lastPath;

    private SettingsWindow? _settings;

    private CaptureLauncherWindow? _captureLauncher;

    private TrayOverlayWindow? _trayOverlay;

    private bool _launcherNeedsFlush;

    private RecorderWindow? _recorderWindow;

    private ExportWindow? _exportWindow;

    private Task? _stopping;

    private IRecording? _recorder;

    private string? _recordPath;

    private bool _schedTicking;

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

    private readonly ShutdownSignal? _closeSignal;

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
        ApplyOcrSettings(_prefs);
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
            // Left-click is the app's front door: the panel of tiles. The short tray menu stays
            // one right-click away and is also reachable from the panel itself.
            if (e.Button == WinForms.MouseButtons.Left) ShowTrayOverlay();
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
        // Let an installer upgrade over us: it closes a running copy with WM_CLOSE and then waits
        // five seconds, and a tray app with no window would hear nothing and be killed.
        _closeSignal = ShutdownSignal.TryCreate(() =>
        {
            if (_videoBridge is { } bridge)
            {
                // Windows may end the process as soon as WM_ENDSESSION returns.
                bridge.SealExternalShutdown();
                RestorePrintScreenOnExit();
            }
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!_disposed) Application.Current?.Shutdown();
            });
        }, _videoBridge is null ? null : HandleSessionQuery);
        if (_videoBridge is not null) Application.Current.Dispatcher.ShutdownStarted += OnVideoDispatcherShutdown;
        if (warn is not null) Notify("Snipit", warn, null);
        MonitorEnumerator.Refresh();
        Log.Info("Snipit started");
        _ = Task.Run(WgcCapture.Prewarm);   // §1.4: warm the WGC pipeline so the first capture is not the slow one
    }

    private bool _disposed;

    private bool _resumePrintScreen;
    private int? _releasedPrintScreen;

    private void HandleSessionQuery(bool ending)
    {
        _videoBridge!.SetSessionEnding(ending);
        try
        {
            if (ending)
            {
                _resumePrintScreen = _prefs.PrintScreenPriorRecorded && PrintScreenKey.Read() == 0;
                _releasedPrintScreen = PrintScreenKey.Prior(_prefs.PrintScreenSnippingPrior);
                RestorePrintScreenOnExit();
            }
            else if (_resumePrintScreen)
            {
                _resumePrintScreen = false;
                if (PrintScreenKey.Read() != _releasedPrintScreen) return;
                _prefs.PrintScreenSnippingPrior = _releasedPrintScreen ?? -1;
                _prefs.PrintScreenPriorRecorded = true;
                SavePrefs();
                PrintScreenKey.Write(0);
            }
        }
        catch (Exception ex) { Log.Error("Could not update Print Screen during session change", ex); }
    }

    private void RestorePrintScreenOnExit()
    {
        try { if (PrintScreenKey.Restore(_prefs)) SavePrefs(); }
        catch (Exception ex) { Log.Error("Could not restore the Print Screen switch on exit", ex); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_videoBridge is { } bridge)
        {
            bridge.SealExternalShutdown(); // State only. Never join a dispatcher continuation here.
            if (Application.Current is { } app) app.Dispatcher.ShutdownStarted -= OnVideoDispatcherShutdown;
        }
        _captureLauncher?.Close();
        _trayOverlay?.Close();
        _exportWindow?.Close();
        _recorderWindow?.Close();
        _scheduledStillWindow?.Close();
        CancelSchedule();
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
        _closeSignal?.Dispose();
        // Give Print Screen back (owner direction, 2026-11-13): restore the Windows
        // switch to the state recorded before the override, and clear the record so
        // the next start records fresh. A crash skips this — the record survives, so
        // the next clean exit still restores the true original state.
        RestorePrintScreenOnExit();
        _uia.Dispose();
        // Release the WinRT OCR engine: the tray process may outlive its last read by hours.
        OcrService.ReleaseEngine();
        Log.Info("Snipit stopped");
    }

}
