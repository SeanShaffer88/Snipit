using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// The recording surface: pick a monitor (or the last capture region), a frame
/// rate, Start / Stop. The host owns the recorder itself; this window only
/// drives it through the callbacks and mirrors its state on a timer, so a stop
/// from the tray shows here too.
/// </summary>
internal sealed class RecorderWindow : Window
{
    private readonly IReadOnlyList<MonitorInfo> _monitors;
    private readonly Func<RecordRequest, Task<string?>> _start;
    private readonly Func<Task> _stop;
    private readonly Action<bool> _setPaused;
    private readonly Func<(bool Recording, string? Path, TimeSpan Elapsed, bool Paused)> _state;
    private readonly Func<RecordRequest, string, string, string?> _schedule;
    private readonly Action _cancelSchedule;
    private readonly Func<bool> _isScheduled;
    private readonly Func<Task<RectPx?>> _pickRegion;
    private readonly Action<RectPx> _saveRegion;
    private readonly Action<string> _showOutput;
    private readonly Func<bool> _isStarting;
    private readonly Func<bool> _startCancelling;
    private readonly Action _cancelStart;
    private RectPx? _regionRect;
    private string _regionSource = "";
    private readonly Button _pickBtn = new() { Content = "Pick region…", Padding = new Thickness(14, 5, 14, 5) };
    private readonly TextBlock _regionInfo = new() { TextWrapping = TextWrapping.Wrap, Foreground = TesselTheme.Muted, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox _maxMin = new(), _maxMb = new(), _at = new(), _dur = new();
    private readonly Button _scheduleBtn = new() { Padding = new Thickness(14, 5, 14, 5) };
    private RecorderScheduleButton _shownSchedule;
    private readonly ComboBox _monitor = new(), _fps = new(), _quality = new(), _format = new(), _size = new();
    private readonly CheckBox _region = new() { Content = "Record a region instead of the whole monitor" };
    private readonly CheckBox _sysAudio = new() { Content = "System sound" };
    private readonly CheckBox _mic = new() { Content = "Microphone" };
    private readonly CheckBox _webcam = new() { Content = "Webcam overlay" };
    private readonly ComboBox _corner = new();
    private readonly CheckBox _mirror = new() { Content = "Mirror webcam" };
    private readonly CheckBox _round = new() { Content = "Round webcam" };
    private readonly Button _toggle = new() { Content = "Start recording", Padding = new Thickness(14, 5, 14, 5) };
    private readonly Button _exportBtn = new() { Content = "Export…", Padding = new Thickness(14, 5, 14, 5) };
    private readonly Button _pauseBtn = new() { Content = "Pause", Padding = new Thickness(14, 5, 14, 5) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = TesselTheme.Muted };
    private readonly TextBlock _error = new() { Foreground = TesselTheme.Danger, TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _regionAvailable;
    private bool _busy;
    private string? _lastPath;

    public RecorderWindow(IReadOnlyList<MonitorInfo> monitors, Preferences prefs,
        Func<RecordRequest, Task<string?>> start, Func<Task> stop, Action<bool> setPaused,
        Func<(bool Recording, string? Path, TimeSpan Elapsed, bool Paused)> state,
        Func<RecordRequest, string, string, string?> schedule, Action cancelSchedule, Func<bool> isScheduled,
        Func<Task<RectPx?>> pickRegion, Action<RectPx> saveRegion, Action<string> showOutput,
        Func<bool>? isStarting = null, Func<bool>? startCancelling = null, Action? cancelStart = null)
    {
        _monitors = monitors; _start = start; _stop = stop; _setPaused = setPaused; _state = state;
        _schedule = schedule; _cancelSchedule = cancelSchedule; _isScheduled = isScheduled;
        _pickRegion = pickRegion; _saveRegion = saveRegion; _showOutput = showOutput;
        _isStarting = isStarting ?? (() => false);
        _startCancelling = startCancelling ?? (() => false);
        _cancelStart = cancelStart ?? (() => { });
        Title = "Snipit — Record screen";
        SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;

        _monitor.ItemsSource = monitors.Select(m => m.Label).ToList();
        int primary = 0;
        for (int i = 0; i < monitors.Count; i++) if (monitors[i].IsPrimary) { primary = i; break; }
        _monitor.SelectedIndex = primary;
        _monitor.ToolTip = "The monitor to record.";
        _fps.ItemsSource = new[] { 15, 24, 30, 60 };
        _fps.SelectedItem = RecordingPlan.ClampFps(prefs.RecordingFps);
        _fps.ToolTip = "Frames per second for the recording.";
        _quality.ItemsSource = RecordingQuality.All;
        _quality.SelectedItem = RecordingQuality.Sanitize(prefs.RecordingQualityName);
        _quality.ToolTip = "Encoding quality. Higher looks better and makes bigger files.";
        _size.ItemsSource = RecordingSize.All;
        _size.SelectedItem = RecordingSize.Sanitize(prefs.RecordingSizeName);
        _size.ToolTip = "Output size cap. Smaller sizes make smaller files; the recording is never upscaled.";
        _format.ItemsSource = new[] { RecordingEncoder.HardwareFormat, RecordingEncoder.SoftwareFormat, RecordingEncoder.GifFormat };
        _format.SelectedItem = RecordingEncoder.FormatFor(prefs.RecordingEncoderName);
        _format.ToolTip = "MP4 normally uses hardware encoding. Choose MP4 (software encoding) if the hardware encoder cannot start. GIF is silent and limited to 20 frames per second.";
        _format.SelectionChanged += (_, _) => Refresh();
        _region.IsChecked = false;
        if (prefs.RecordingRegion is { Length: 4 } pr) { _regionRect = new RectPx(pr[0], pr[1], pr[2], pr[3]); _regionSource = "picked region"; }
        else if (prefs.LastCaptureRect is { Length: 4 } lr) { _regionRect = new RectPx(lr[0], lr[1], lr[2], lr[3]); _regionSource = "last capture"; }
        _regionAvailable = _regionRect is not null;
        _region.IsEnabled = _regionAvailable;
        _region.ToolTip = "Records only a rectangle of the screen instead of a whole monitor. Pick one with the button below, or reuse the rectangle of your most recent capture.";
        _pickBtn.ToolTip = "Drag a rectangle on the screen to use as the recording area. It is remembered for next time.";
        _pickBtn.Click += async (_, _) => await PickRegionAsync();
        RefreshRegionInfo();
        _sysAudio.IsChecked = prefs.RecordSystemAudio;
        _sysAudio.ToolTip = "Records what the computer plays (system sound) into the video.";
        _mic.IsChecked = prefs.RecordMic;
        _mic.ToolTip = "Records the default microphone into the video, mixed with the system sound.";
        _webcam.IsChecked = prefs.RecordWebcam;
        _webcam.ToolTip = "Shows the default camera in a corner of the recording. Uses the (slower) pixel path for every frame.";
        _corner.ItemsSource = new[] { "BottomRight", "BottomLeft", "TopRight", "TopLeft" };
        _corner.SelectedItem = PipLayout.ParseCorner(prefs.WebcamCorner).ToString();
        _corner.ToolTip = "Which corner the webcam overlay sits in.";
        _corner.IsEnabled = _webcam.IsChecked == true;
        _webcam.Checked += (_, _) => { _corner.IsEnabled = true; _mirror.IsEnabled = true; _round.IsEnabled = true; };
        _webcam.Unchecked += (_, _) => { _corner.IsEnabled = false; _mirror.IsEnabled = false; _round.IsEnabled = false; };
        _mirror.IsChecked = prefs.WebcamMirrored;
        _mirror.ToolTip = "Flips the webcam feed horizontally, like a mirror.";
        _mirror.IsEnabled = _webcam.IsChecked == true;
        _round.IsChecked = prefs.WebcamRound;
        _round.ToolTip = "Clips the webcam feed to a circle.";
        _round.IsEnabled = _webcam.IsChecked == true;
        _maxMin.Text = prefs.RecordMaxMinutes.ToString();
        _maxMin.ToolTip = "Stop the recording after this many minutes. 0 = no limit.";
        _maxMb.Text = prefs.RecordMaxMb.ToString();
        _maxMb.ToolTip = "Stop the recording when the file reaches this many MB. 0 = no limit.";
        _at.ToolTip = "Start time for a scheduled recording, 24-hour HH:MM. A time already past today means tomorrow.";
        _dur.ToolTip = "How many minutes the scheduled recording runs. 0 = until you stop it.";
        _scheduleBtn.ToolTip = "Arms a one-shot scheduled recording with the settings above.";
        _scheduleBtn.Click += (_, _) => OnSchedule();
        _toggle.ToolTip = "Starts, cancels preparation, or stops the recording.";
        System.Windows.Automation.AutomationProperties.SetAutomationId(_toggle, "RecorderToggle");
        _pauseBtn.ToolTip = "Pauses the recording — the paused time is cut from the video and the audio. Resume continues seamlessly.";
        _exportBtn.ToolTip = "Convert the recording you just made to WebM, AV1, MKV, a palette GIF or audio-only with the bundled FFmpeg.";
        _exportBtn.IsEnabled = false;
        _exportBtn.Click += (_, _) => { if (_lastPath is { } saved) _showOutput(saved); };
        _pauseBtn.Click += (_, _) => { var (_, _, _, paused) = _state(); _setPaused(!paused); Refresh(); };
        _status.Text = "Ready.";

        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        int row = 0;
        void Add(string label, UIElement c)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, Margin = new Thickness(0, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(l, row); Grid.SetRow(c, row); Grid.SetColumn(c, 1);
            grid.Children.Add(l); grid.Children.Add(c); row++;
        }
        Add("Monitor", _monitor);
        var regionStack = new StackPanel();
        regionStack.Children.Add(_region);
        regionStack.Children.Add(_pickBtn);
        regionStack.Children.Add(_regionInfo);
        Add("", regionStack);
        Add("Format", _format);
        Add("Frame rate", _fps);
        Add("Quality", _quality);
        Add("Output size", _size);
        Add("Audio", _sysAudio);
        Add("", _mic);
        Add("", _webcam);
        Add("Webcam corner", _corner);
        Add("", _mirror);
        Add("", _round);
        Add("Max minutes", _maxMin);
        Add("Max size (MB)", _maxMb);
        Add("", _toggle);
        Add("", _pauseBtn);
        Add("", _exportBtn);
        Add("Start at", _at);
        Add("For minutes", _dur);
        Add("", _scheduleBtn);
        Add("", _status);
        Add("", _error);
        Content = grid;
        TesselTheme.Apply(this);
        // Explicit names survive custom checkbox templates and allow keyboard
        // and automation clients to identify the three independent device choices.
        System.Windows.Automation.AutomationProperties.SetName(_format, "Recording format and encoder");
        System.Windows.Automation.AutomationProperties.SetAutomationId(_format, "RecorderFormatEncoder");
        System.Windows.Automation.AutomationProperties.SetName(_sysAudio, "System sound");
        System.Windows.Automation.AutomationProperties.SetAutomationId(_sysAudio, "RecorderSystemAudio");
        System.Windows.Automation.AutomationProperties.SetName(_mic, "Microphone");
        System.Windows.Automation.AutomationProperties.SetAutomationId(_mic, "RecorderMicrophone");
        System.Windows.Automation.AutomationProperties.SetName(_webcam, "Webcam overlay");
        System.Windows.Automation.AutomationProperties.SetAutomationId(_webcam, "RecorderWebcam");


        _toggle.Click += async (_, _) => await ToggleAsync();
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
        Refresh();
    }

    /// <summary>Bring audio options into keyboard focus without changing any device choices.</summary>
    internal void FocusAudioOptions() => Dispatcher.BeginInvoke(() => { if (_sysAudio.IsEnabled) _sysAudio.Focus(); });

    internal RecordRequest? BuildRequest(out string? error)
    {
        error = null;
        if (!int.TryParse(_maxMin.Text, out int maxMin) || maxMin is < 0 or > 1440) { error = "Max minutes must be 0 to 1440."; return null; }
        if (!int.TryParse(_maxMb.Text, out int maxMb) || maxMb is < 0 or > 102400) { error = "Max size must be 0 to 102400 MB."; return null; }
        int idx = Math.Clamp(_monitor.SelectedIndex, 0, _monitors.Count - 1);
        int fps = _fps.SelectedItem is int f ? f : RecordingPlan.DefaultFps;
        return new RecordRequest(_monitors[idx], _region.IsChecked == true, fps,
            _sysAudio.IsChecked == true, _mic.IsChecked == true,
            _quality.SelectedItem as string ?? RecordingQuality.Default,
            _webcam.IsChecked == true, _corner.SelectedItem as string ?? "BottomRight",
            _mirror.IsChecked == true, _round.IsChecked == true,
            maxMin, maxMb, RecordingEncoder.IsGif(_format.SelectedItem as string),
            _size.SelectedItem as string ?? RecordingSize.Default,
            _region.IsChecked == true ? _regionRect : null,
            RecordingEncoder.UseSoftware(_format.SelectedItem as string));
    }

    private void RefreshRegionInfo()
    {
        _regionInfo.Text = _regionRect is { } r
            ? $"Region: {r.Width}×{r.Height} at {r.X},{r.Y} ({_regionSource})."
            : "No region yet — pick one, or take a region capture first.";
    }

    private async Task PickRegionAsync()
    {
        if (_isStarting() || _startCancelling()) return;
        Hide();
        RectPx? picked;
        try { picked = await _pickRegion(); }
        finally { Show(); Activate(); }
        if (picked is not { } r) return;
        _saveRegion(r);
        _regionRect = r; _regionSource = "picked region";
        _regionAvailable = true;
        _region.IsEnabled = true; _region.IsChecked = true;
        RefreshRegionInfo();
        _status.Text = "Recording region set.";
    }

    private void RefreshScheduleButton()
    {
        _shownSchedule = new(_isScheduled());
        _scheduleBtn.Content = _shownSchedule.Label;
        _scheduleBtn.IsEnabled = _isScheduled() || (!_isStarting() && !_startCancelling());
    }

    private void OnSchedule()
    {
        _error.Text = "";
        switch (_shownSchedule.ResolveClick(_isScheduled()))
        {
            case RecorderScheduleClick.RefreshOnly:
                Refresh();
                return;
            case RecorderScheduleClick.Cancel:
                _cancelSchedule();
                RefreshScheduleButton();
                _status.Text = "Schedule cancelled.";
                return;
        }
        var req = BuildRequest(out var error);
        if (req is null) { _error.Text = error; return; }
        string? err = _schedule(req, _at.Text.Trim(), _dur.Text.Trim());
        RefreshScheduleButton();
        if (err is not null) { _error.Text = err; return; }
        _status.Text = $"Scheduled: starts at {_at.Text.Trim()}, runs {_dur.Text.Trim()} min.";
    }

    private async Task ToggleAsync()
    {
        if (_isStarting())
        {
            _cancelStart();
            Refresh();
            return;
        }
        if (_busy) return;
        _error.Text = "";
        var (recording, _, _, _) = _state();
        _busy = true; _toggle.IsEnabled = false;
        try
        {
            if (recording) await _stop();
            else
            {
                var req = BuildRequest(out var buildError);
                if (req is null) { _error.Text = buildError; return; }
                var starting = _start(req);
                Refresh();
                string? error = await starting;
                if (error is not null) _error.Text = error;
            }
        }
        finally { _busy = false; _toggle.IsEnabled = true; Refresh(); }
    }

    private void Refresh()
    {
        var (recording, path, elapsed, paused) = _state();
        bool starting = _isStarting();
        bool blocked = starting || recording;
        if (!recording && !starting && path is not null) _lastPath = path;
        _exportBtn.IsEnabled = _lastPath is not null && File.Exists(_lastPath) && !blocked;
        bool mp4 = _lastPath is not null && Path.GetExtension(_lastPath).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
        _exportBtn.Content = mp4 ? "Review last clip…" : "Export…";
        _exportBtn.ToolTip = mp4 ? "Preview and trim the saved MP4." : "Convert the saved animation with FFmpeg.";
        System.Windows.Automation.AutomationProperties.SetName(_exportBtn, mp4 ? "Review last clip" : "Export");
        _toggle.Content = starting ? (_startCancelling() ? "Cancelling start…" : "Cancel start") : recording ? "Stop recording" : "Start recording";
        _toggle.IsEnabled = starting ? !_startCancelling() : !_busy && !_startCancelling();
        _pauseBtn.Content = paused ? "Resume" : "Pause";
        _pauseBtn.IsEnabled = recording;
        RefreshScheduleButton();
        bool gif = RecordingEncoder.IsGif(_format.SelectedItem as string);
        _monitor.IsEnabled = !blocked; _fps.IsEnabled = !blocked; _quality.IsEnabled = !blocked && !gif; _format.IsEnabled = !blocked;
        _sysAudio.IsEnabled = !blocked && !gif; _mic.IsEnabled = !blocked && !gif;
        _webcam.IsEnabled = !blocked; _corner.IsEnabled = !blocked && _webcam.IsChecked == true;
        _mirror.IsEnabled = !blocked && _webcam.IsChecked == true; _round.IsEnabled = !blocked && _webcam.IsChecked == true;
        _region.IsEnabled = !blocked && _regionAvailable;
        _pickBtn.IsEnabled = !starting && !_startCancelling();
        _status.Text = starting ? (_startCancelling() ? "Cancelling recording start…" : "Preparing recording…") : _startCancelling() ? "Recorder cleanup could not be confirmed; restart Snipit." : recording
            ? paused ? $"Paused — {elapsed:mm\\:ss} → {path}" : $"Recording… {elapsed:mm\\:ss} → {path}"
            : path is not null ? $"Saved: {path}" : "Ready.";
    }
}
