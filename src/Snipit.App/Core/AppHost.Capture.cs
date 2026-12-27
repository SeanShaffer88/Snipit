using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;
using WinForms = System.Windows.Forms;
namespace Snipit;

/// <summary>AppHost — capture part. Split from AppHost.cs; a pure move, no behavior change.</summary>
internal sealed partial class AppHost
{
    /// <summary>
    /// Opens the FFmpeg export dialog. With <paramref name="lastRecording"/> (the tray command) it
    /// starts from the most recent recording when that file still exists; the Recorder window calls
    /// it with the recording it just made, so exporting is never a matter of retyping a path.
    /// </summary>
    private void ShowExport(string? lastRecording)
    {
        if (_exportWindow is not null) { _exportWindow.Activate(); return; }
        string? initial = lastRecording is not null && File.Exists(lastRecording) ? lastRecording
            : _recordPath is not null && File.Exists(_recordPath) ? _recordPath : null;
        _exportWindow = new ExportWindow(initial, _prefs, Notify);
        _exportWindow.Closed += (_, _) => _exportWindow = null;
        _exportWindow.Show();
        _exportWindow.Activate();
    }

    private void RunPrintScreenCommand()
    {
        // The global key is delivered on the UI thread. Resolve and dismiss synchronously,
        // before issuing a new action, so a second press never queues another launcher.
        var activation = LauncherActions.PrintScreen(_router.IsBusy, _captureLauncher is not null, _prefs.QuickMode);
        DismissCaptureLauncher();
        switch (activation)
        {
            case PrintScreenActivation.CancelCapture: _router.Cancel(); break;
            case PrintScreenActivation.DismissLauncher: break;
            case PrintScreenActivation.InstantCapture: _ = _router.RunInstantFullScreenAsync(overrideDelay: 0); break;
            case PrintScreenActivation.OpenLauncher: ShowCaptureLauncher(); break;
        }
    }

    private Task CaptureSessionAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunSessionAsync(origin: origin));

    private Task CaptureRegionAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunSessionAsync(initialMode: PickMode.Region, origin: origin));

    private Task CaptureWindowAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunSessionAsync(initialMode: PickMode.Window, origin: origin));

    private Task CaptureMenuAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunSessionAsync(menuCapture: true, origin: origin));

    private Task CaptureTextAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunSessionAsync(text: true, origin: origin));

    private Task CaptureScrollingAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunSessionAsync(scroll: true, origin: origin));

    private Task MeasureAreaAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunSessionAsync(measured: rect =>
        Notify("Area measured", $"{rect.Width} x {rect.Height} pixels.", null), origin: origin));

    private Task DispatchPickerAsync(CaptureLauncherOrigin origin, Func<Task<bool>> run) => DispatchCaptureActionAsync(async () =>
    {
        bool returnToOrigin = await run();
        // Only the completed router may request the return, never cancellation of
        // the global session, a successful capture, an error or another live surface.
        if (returnToOrigin && origin.CanReturn && !_disposed && !_upgradeClosing && !_router.IsBusy &&
            _captureLauncher is null && _trayOverlay is null)
            ShowCaptureLauncher(origin);
    });

    private ScheduledStillWindow? _scheduledStillWindow;

    private void ShowScheduledStill()
    {
        if (_scheduledStillWindow is not null) { _scheduledStillWindow.Activate(); return; }
        var window = new ScheduledStillWindow(() => _prefs,
            () => !_disposed && !_router.IsBusy && _recorder is null && !_recordingStart.Pending && !_recordingStart.Poisoned && _interval is null,
            ApplyOcrSettings);
        _scheduledStillWindow = window;
        window.Closed += (_, _) => _scheduledStillWindow = null;
        window.Show();
    }

    private Task CaptureColorAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunColorPickAsync(origin));

    private Task CaptureFullScreenAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunInstantFullScreenAsync(origin: origin));

    private Task CaptureAllScreensAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunInstantFullScreenAsync(FullScreenTarget.All, origin: origin));

    private Task CaptureRepeatLastAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunRepeatLastAsync(origin));

    private Task CapturePresetAsync(CaptureLauncherOrigin origin) => DispatchPickerAsync(origin, () => _router.RunPresetAsync(origin));

    private Task ToggleIntervalCommandAsync() => DispatchCaptureActionAsync(ToggleIntervalAsync);

    private Task StopRecordingCommandAsync() => StopRecordingAsync(review: true);

    private void ShowCaptureLauncher() => ShowCaptureLauncher(default);

    private void ShowCaptureLauncher(CaptureLauncherOrigin previous)
    {
        if (_disposed || _upgradeClosing) return;
        if (_router.IsBusy || _recorder is not null || _recordingStart.Pending || _recordingStart.Poisoned || _interval is not null)
        {
            Notify("Snipit", "Finish the active capture before opening the launcher.", null);
            return;
        }
        if (_captureLauncher is not null) { _captureLauncher.Activate(); return; }
        var monitors = MonitorEnumerator.Refresh();
        var (x, y) = MonitorEnumerator.CursorPos();
        // Returning uses the original physical pointer anchor. If its display
        // disappeared, fall back to the current pointer and clamp as usual.
        if (previous.CanReturn && monitors.Any(m => m.Bounds.Contains(previous.X, previous.Y)))
            (x, y) = (previous.X, previous.Y);
        var monitor = VirtualDesktop.MonitorAt(monitors, x, y) ?? monitors.FirstOrDefault();
        if (monitor is null) return;
        string style = previous.CanReturn ? previous.Style! : LauncherActions.SanitizeStyle(_prefs.CaptureLauncherStyle);
        var origin = new CaptureLauncherOrigin(style, x, y);
        void RunFromLauncher(string id) => _commands.Run(id, origin);
        Window launcher = style == LauncherActions.Bar
            ? new CaptureLauncherWindow(monitor, DispatchCaptureAction, RunFromLauncher, _prefs.LauncherTheme, _prefs.LauncherAccent)
            : new RadialCaptureLauncherWindow(monitor, x, y, DispatchCaptureAction, RunFromLauncher, _prefs.RadialToolIds,
                _prefs.RadialOuterCount, _prefs.LauncherTheme, _prefs.LauncherAccent);
        _captureLauncher = launcher;
        launcher.Closed += (_, _) =>
        {
            if (ReferenceEquals(_captureLauncher, launcher)) _captureLauncher = null;
            _launcherNeedsFlush = true;
        };
        launcher.Show();
        launcher.Activate();
    }

    /// <summary>Runs a capture action after (optionally) dismissing the launcher, keeping UI-thread affinity, and returns the work's task so failures can be observed.</summary>
    private async Task DispatchCaptureActionAsync(Func<Task> action)
    {
        if (_captureLauncher is null && _trayOverlay is null && !_launcherNeedsFlush)
        {
            await action();
            return;
        }
        _captureLauncher?.Close();
        _trayOverlay?.Close();
        // An async lambda here would bind to the Action overload, i.e. async void: the await
        // would return at the lambda's first await and a later failure would never be seen.
        // Queue a real Func<Task> and await it to completion instead.
        async Task RunAsync()
        {
            DismissCaptureLauncher();
            await action();
        }
        var op = Application.Current.Dispatcher.InvokeAsync(new Func<Task>(RunAsync),
            System.Windows.Threading.DispatcherPriority.Background);
        await op.Task.Unwrap();
    }

    private void DispatchCaptureAction(Action action) =>
        _ = DispatchCaptureActionAsync(() => { action(); return Task.CompletedTask; });

    private void DismissCaptureLauncher()
    {
        _captureLauncher?.Close();
        _trayOverlay?.Close();
        if (!_launcherNeedsFlush) return;
        _launcherNeedsFlush = false;
        CaptureLauncherWindow.FlushDismissal();
    }

}
