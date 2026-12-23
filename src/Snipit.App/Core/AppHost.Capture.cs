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

    private Task CaptureSessionAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync());

    private Task CaptureRegionAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync(initialMode: PickMode.Region));

    private Task CaptureWindowAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync(initialMode: PickMode.Window));

    private Task CaptureMenuAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync(menuCapture: true));

    private Task CaptureTextAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync(text: true));

    private Task CaptureScrollingAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync(scroll: true));

    private Task MeasureAreaAsync() => DispatchCaptureActionAsync(() => _router.RunSessionAsync(measured: rect =>
        Notify("Area measured", $"{rect.Width} x {rect.Height} pixels.", null)));

    private ScheduledStillWindow? _scheduledStillWindow;

    private void ShowScheduledStill()
    {
        if (_scheduledStillWindow is not null) { _scheduledStillWindow.Activate(); return; }
        var window = new ScheduledStillWindow(() => _prefs,
            () => !_disposed && !_router.IsBusy && _recorder is null && _interval is null,
            ApplyOcrSettings);
        _scheduledStillWindow = window;
        window.Closed += (_, _) => _scheduledStillWindow = null;
        window.Show();
    }

    private Task CaptureColorAsync() => DispatchCaptureActionAsync(() => _router.RunColorPickAsync());

    private Task CaptureFullScreenAsync() => DispatchCaptureActionAsync(() => _router.RunInstantFullScreenAsync());

    private Task CaptureAllScreensAsync() => DispatchCaptureActionAsync(() => _router.RunInstantFullScreenAsync(FullScreenTarget.All));

    private Task CaptureRepeatLastAsync() => DispatchCaptureActionAsync(() => _router.RunRepeatLastAsync());

    private Task CapturePresetAsync() => DispatchCaptureActionAsync(() => _router.RunPresetAsync());

    private Task ToggleIntervalCommandAsync() => DispatchCaptureActionAsync(ToggleIntervalAsync);

    private Task StopRecordingCommandAsync() => StopRecordingAsync(review: true);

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
        Window launcher = _prefs.CaptureLauncherStyle == LauncherActions.Bar
            ? new CaptureLauncherWindow(monitor, DispatchCaptureAction, _commands.Run)
            : new RadialCaptureLauncherWindow(monitor, x, y, DispatchCaptureAction, _commands.Run, _prefs.RadialToolIds);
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
