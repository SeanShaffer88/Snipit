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

    private Window? _captureLauncher;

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
        _prefs = AppPaths.LoadPreferences(out string? warn, out bool portableChanged);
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
            // Left-click opens the compact searchable command palette. The short tray menu stays
            // one right-click away and is also reachable from the panel itself.
            if (!_upgradeClosing && e.Button == WinForms.MouseButtons.Left) ShowTrayOverlay();
        };
        _tray.BalloonTipClicked += (_, _) => OpenLastFolder();
        _tray.Visible = _prefs.ShowTrayIcon;
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) =>
            Application.Current?.Dispatcher.InvokeAsync(() => { if (!_upgradeClosing) { RestoreTrayIcon(); ShowSettings(); } }),
            null, Timeout.Infinite, executeOnlyOnce: false);
        // Existing Windows Print Screen override is used only for the default shortcut.
        // With an alternate shortcut, recover any outstanding recorded override.
        try
        {
            if (_prefs.LauncherHotkey == CaptureHotkey.Default) TakePrintScreen();
            else if (PrintScreenKey.Restore(_prefs)) SavePrefs();
            if (portableChanged) SavePrefs();
        }
        catch (Exception ex) { Log.Error("Could not reconcile the Print Screen override", ex); }

        _hotkeys.HotkeyPressed += () => _commands.Run(CommandIds.CapturePrintScreen);
        _hotkeys.StatusChanged += UpdateHotkeyStatus;
        int? registrationError = _hotkeys.Register(CaptureHotkey.Parse(_prefs.LauncherHotkey));
        if (registrationError.HasValue && _prefs.LauncherHotkey == CaptureHotkey.Default)
        {
            // Do not leave the system shortcut disabled when Snipit failed to claim it.
            try { if (PrintScreenKey.Restore(_prefs)) SavePrefs(); }
            catch (Exception ex) { Log.Error("Could not restore Print Screen after registration failed", ex); }
        }
        // Standard MSI upgrades ask this hidden window for a busy-checked,
        // cooperative close; an ambiguous or busy app remains running.
        _closeSignal = ShutdownSignal.TryCreate(() => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            Application.Current?.Shutdown();
        }), TryUpgradeClose);
        if (warn is not null) Notify("Snipit", warn, null);
        MonitorEnumerator.Refresh();
        Log.Info("Snipit started");
        _ = Task.Run(WgcCapture.Prewarm);   // §1.4: warm the WGC pipeline so the first capture is not the slow one
    }

    private bool _disposed;
    private bool _upgradeClosing;
    private bool TryUpgradeClose()
    {
        var app = Application.Current;
        if (_disposed || _upgradeClosing || app is null || AppPaths.Portable ||
            _commands.IsExecuting || _router.IsBusy || _recorder is not null || _stopping is not null ||
            _schedReq is not null || _schedTicking || _interval is not null || _launcherNeedsFlush ||
            WorkflowRunner.IsBusy || app.Windows.Count != 0)
            return false;

        // Seal the command dispatch before queuing shutdown. An editor, capture,
        // timer or asynchronous command never gets cancelled by the installer.
        _upgradeClosing = true;
        _commands.SealForUpgrade();
        app.Dispatcher.BeginInvoke(() => app.Shutdown(), System.Windows.Threading.DispatcherPriority.Send);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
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
        try { if (PrintScreenKey.Restore(_prefs)) SavePrefs(); }
        catch (Exception ex) { Log.Error("Could not restore the Print Screen switch on exit", ex); }
        _uia.Dispose();
        // Release the WinRT OCR engine: the tray process may outlive its last read by hours.
        OcrService.ReleaseEngine();
        Log.Info("Snipit stopped");
    }

}
