using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>One visible scheduled still. The request belongs to this window and is never saved.</summary>
internal sealed class ScheduledStillWindow : Window
{
    private const string Interrupted = "The desktop changed. The capture was cancelled.";
    private readonly Func<Preferences> _preferences;
    private readonly Func<bool> _available;
    private readonly Action<Preferences> _configureOcr;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly ComboBox _monitor = new() { DisplayMemberPath = nameof(MonitorInfo.Label), MinWidth = 225 };
    private readonly TextBox _seconds = new() { Text = "30", MaxLength = 4, MinWidth = 70 };
    private readonly Button _schedule = new() { Content = "Schedule capture", Padding = new Thickness(10, 4, 10, 4) };
    private readonly Button _cancel = new() { Content = "Cancel capture", Padding = new Thickness(10, 4, 10, 4), IsEnabled = false };
    private readonly TextBlock _status = new() { Text = "No capture scheduled.", TextWrapping = TextWrapping.Wrap };
    private ArmedStill? _armed;
    private bool _closed;

    private sealed class ArmedStill(MonitorInfo monitor, Preferences prefs, StillDeadline deadline, long start)
    {
        private string? _reason;
        public MonitorInfo Monitor { get; } = monitor;
        public Preferences Preferences { get; } = prefs;
        public StillDeadline Deadline { get; } = deadline;
        public long Start { get; } = start;
        public string? Reason => Volatile.Read(ref _reason);
        public void Cancel(string reason) => Interlocked.CompareExchange(ref _reason, reason, null);
    }

    public ScheduledStillWindow(Func<Preferences> preferences, Func<bool> available, Action<Preferences> configureOcr)
    {
        _preferences = preferences; _available = available; _configureOcr = configureOcr;
        Title = "Snipit - Schedule still capture";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        AutomationProperties.SetName(this, Title);
        AutomationProperties.SetName(_monitor, "Capture monitor");
        AutomationProperties.SetName(_seconds, "Delay in seconds");
        AutomationProperties.SetAutomationId(_status, "ScheduledCaptureStatus");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _monitor.ToolTip = "Snipit only captures this monitor.";
        _seconds.ToolTip = "Enter 5 to 3600 seconds.";
        RefreshMonitors();

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "Save one screenshot to the output folder. The clipboard does not change.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(Field("Monitor", _monitor));
        panel.Children.Add(Field("Delay (seconds)", _seconds));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 10) };
        _schedule.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(_schedule); buttons.Children.Add(_cancel);
        panel.Children.Add(buttons); panel.Children.Add(_status);
        Content = panel;
        Loaded += (_, _) => TesselTheme.Apply(this);
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) Cancel("Capture cancelled. Keep the schedule window open."); };
        Closed += (_, _) => { _closed = true; Cancel("Capture cancelled."); };
        _schedule.Click += (_, _) => Arm();
        _cancel.Click += (_, _) => Cancel("Capture cancelled.");
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            if (_armed is not null) Cancel("Capture cancelled."); else Close();
            e.Handled = true;
        };
        _timer.Tick += (_, _) => Tick();
    }

    private static FrameworkElement Field(string label, Control control)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        row.Children.Add(new TextBlock { Text = label, Width = 115, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(control);
        return row;
    }

    private void RefreshMonitors()
    {
        var old = _monitor.SelectedItem as MonitorInfo;
        var screens = MonitorEnumerator.Refresh(log: false);
        _monitor.ItemsSource = screens;
        _monitor.SelectedItem = screens.FirstOrDefault(s => s == old) ?? screens.FirstOrDefault(s => s.IsPrimary)
            ?? screens.FirstOrDefault();
    }

    private void Arm()
    {
        if (_armed is not null) return;
        if (!int.TryParse(_seconds.Text, out int seconds) || seconds is < StillDeadline.MinSeconds or > StillDeadline.MaxSeconds)
        {
            _status.Text = "Enter a delay from 5 to 3600 seconds.";
            return;
        }
        if (_monitor.SelectedItem is not MonitorInfo chosen
            || !MonitorEnumerator.Refresh(log: false).Contains(chosen))
        {
            RefreshMonitors();
            _status.Text = "The monitor changed. Select the monitor and try again.";
            return;
        }
        if (!_available() || !InteractiveDesktop.CanCapture())
        {
            _status.Text = "Snipit cannot schedule a capture while the desktop is unavailable or another capture is active.";
            return;
        }

        var prefs = _preferences().Clone();
        var run = new ArmedStill(chosen, prefs, new StillDeadline(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(seconds)),
            Stopwatch.GetTimestamp());
        Volatile.Write(ref _armed, run);
        try
        {
            SystemEvents.PowerModeChanged += OnPowerChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;
            SystemEvents.TimeChanged += OnDesktopChanged;
            SystemEvents.DisplaySettingsChanged += OnDesktopChanged;
            Topmost = true;
            SetControls(armed: true);
            _status.Text = $"Scheduled for {run.Deadline.DueUtc.LocalDateTime:T} on monitor {chosen.Index}.\n"
                + $"Output folder: {Exporter.OutputFolder(prefs)}";
            _timer.Start();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not watch the scheduled capture: " + ex.Message);
            Cancel("Snipit could not schedule the capture.");
        }
    }

    private void SetControls(bool armed)
    {
        _monitor.IsEnabled = _seconds.IsEnabled = _schedule.IsEnabled = !armed;
        _cancel.IsEnabled = armed;
    }

    private void Tick()
    {
        var run = _armed;
        if (run is null) return;
        if (run.Reason is { } reason) { Finish(run, reason); return; }
        switch (run.Deadline.Evaluate(DateTimeOffset.UtcNow, Stopwatch.GetElapsedTime(run.Start)))
        {
            case StillDeadlineState.Missed:
                Finish(run, "Snipit missed the scheduled time. No image was saved.");
                break;
            case StillDeadlineState.Due:
                _timer.Stop(); // Consume the one shot before doing asynchronous work.
                _ = CaptureAsync(run);
                break;
        }
    }

    private async Task CaptureAsync(ArmedStill run)
    {
        try
        {
            _status.Text = "Taking one screenshot...";
            Hide();
            await Dispatcher.Yield(DispatcherPriority.Background);
            CaptureLauncherWindow.FlushDismissal();

            if (!ReferenceEquals(_armed, run)) return;
            var screens = MonitorEnumerator.Refresh(log: false);
            if (run.Reason is not null || !_available() || !InteractiveDesktop.CanCapture() || !screens.Contains(run.Monitor)
                || run.Deadline.Evaluate(DateTimeOffset.UtcNow, Stopwatch.GetElapsedTime(run.Start)) != StillDeadlineState.Due)
            {
                Finish(run, run.Reason ?? "The monitor, desktop, or capture time changed. No image was saved.");
                return;
            }

            var frame = CaptureEngine.Capture(run.Monitor.Bounds, [run.Monitor], run.Preferences.MatteArgb);
            RestoreVisible();
            _status.Text = "Preparing the screenshot...";
            var latest = _preferences();
            run.Preferences.RedactAfterCapture |= latest.RedactAfterCapture;
            _configureOcr(latest);
            // If redaction was enabled while the image was being prepared, discard it rather than
            // treating a prior unredacted frame as approved. It can be captured again deliberately.
            bool redactionChecked = run.Preferences.RedactAfterCapture;
            bool CanSave() => ReferenceEquals(_armed, run) && run.Reason is null && InteractiveDesktop.CanCapture()
                && MonitorEnumerator.Refresh(log: false).Contains(run.Monitor)
                && (!_preferences().RedactAfterCapture || redactionChecked);

            var (_, status) = await SaveCheckedAsync(frame.Image, run.Preferences, CanSave, Exporter.Save);
            if (ReferenceEquals(_armed, run)) Finish(run, run.Reason ?? status);
        }
        catch (Exception ex)
        {
            Log.Error("Scheduled still capture failed", ex);
            if (ReferenceEquals(_armed, run)) Finish(run, "Snipit could not save the scheduled screenshot. See the log.");
        }
        finally { RestoreVisible(); }
    }

    internal static async Task<(string? Path, string Status)> SaveCheckedAsync(BitmapSource image, Preferences prefs,
        Func<bool> canSave, Func<BitmapSource, Preferences, string?, string> save)
    {
        if (!canSave()) return (null, Interrupted);
        var (approved, _, notice) = await ModeRouter.ApplyCapturePostProcessAsync(image, prefs, allowTextClipboard: false);
        if (approved is null) return (null, notice ?? "Snipit could not check the image. It did not save it.");
        if (!canSave()) return (null, Interrupted);
        string path = save(approved, prefs, null);
        return (path, $"Saved to {path}" + (notice is null ? "" : $"\n{notice}"));
    }

    private void RestoreVisible()
    {
        if (_closed || IsVisible) return;
        ShowActivated = false;
        Show();
    }

    private void Cancel(string reason)
    {
        if (_armed is not { } run) return;
        run.Cancel(reason);
        Finish(run, run.Reason!);
    }

    private void Finish(ArmedStill run, string status)
    {
        if (!ReferenceEquals(_armed, run)) return;
        Volatile.Write(ref _armed, null);
        _timer.Stop();
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.SessionEnding -= OnSessionEnding;
        SystemEvents.TimeChanged -= OnDesktopChanged;
        SystemEvents.DisplaySettingsChanged -= OnDesktopChanged;
        if (_closed) return;
        RestoreVisible();
        Topmost = false;
        SetControls(armed: false);
        _status.Text = status;
    }

    private void OnPowerChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is PowerModes.Suspend or PowerModes.Resume) Interrupt();
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => Interrupt();
    private void OnSessionEnding(object? sender, SessionEndingEventArgs e) => Interrupt();
    private void OnDesktopChanged(object? sender, EventArgs e) => Interrupt();

    private void Interrupt()
    {
        if (Volatile.Read(ref _armed) is not { } run) return;
        run.Cancel(Interrupted);
        _ = Dispatcher.BeginInvoke(() => Finish(run, run.Reason!));
    }
}
