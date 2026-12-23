using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Snipit.Core;

namespace Snipit;

internal sealed class RecordingReviewWindow : Window
{
    private const double MinClip = 0.1;
    private readonly string _path;
    private readonly string? _ffmpeg;
    private readonly Action<string> _onExport;
    private readonly Func<BitmapSource, CancellationToken, Task<string>> _openFrameEditor;
    private readonly ClipPlaybackHost _player = new() { Focusable = false, Visibility = Visibility.Hidden };
    private readonly Image _still = new() { Stretch = Stretch.Uniform, Focusable = false };
    private readonly Slider _position = new()
    {
        Minimum = 0, Maximum = 1, SmallChange = 0.05, LargeChange = 1,
        IsMoveToPointEnabled = true, IsEnabled = false, Margin = new Thickness(0, 10, 0, 4)
    };
    private readonly TextBlock _range = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Text = "Loading preview…" };
    private readonly Button _play = Button("Play clip");
    private readonly Button _start = Button("Set start");
    private readonly Button _end = Button("Set end");
    private readonly Button _reset = Button("Reset trim");
    private readonly Button _save = Button("Export trimmed MP4…");
    private readonly Button _cancel = Button("Cancel export");
    private readonly Button _editFrame = Button("Edit this frame");
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly DispatcherTimer _stillDelay = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private CancellationTokenSource? _pendingFrame;
    private double _duration, _first, _last;
    private bool _playing, _syncing, _closed, _closeAfterExport;
    private CancellationTokenSource? _export;
    private CancellationTokenSource? _editingFrame;

    public RecordingReviewWindow(string recordingPath, string? ffmpeg, Action<string> openFormats, Action<string> onExport,
        Func<BitmapSource, CancellationToken, Task<string>> openFrameEditor)
    {
        _path = Path.GetFullPath(recordingPath);
        _ffmpeg = ffmpeg;
        _onExport = onExport;
        _openFrameEditor = openFrameEditor;
        Title = "Snipit - Review recording";
        Width = Math.Min(780, SystemParameters.WorkArea.Width);
        Height = Math.Min(580, SystemParameters.WorkArea.Height);
        MinWidth = Math.Min(440, Width);
        MinHeight = Math.Min(345, Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        AutomationProperties.SetName(_position, "Recording position in seconds");
        AutomationProperties.SetAutomationId(_position, "ReviewPosition");
        AutomationProperties.SetAutomationId(_start, "ReviewSetStart");
        AutomationProperties.SetAutomationId(_end, "ReviewSetEnd");
        AutomationProperties.SetAutomationId(_save, "ReviewExport");
        AutomationProperties.SetAutomationId(_editFrame, "ReviewEditFrame");
        AutomationProperties.SetAutomationId(_status, "ReviewStatus");
        _editFrame.ToolTip = "Pause on a frame to edit a still image. This does not change the recording.";
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _start.ToolTip = "Start the exported clip at the playhead.";
        _end.ToolTip = "End the exported clip at the playhead.";
        _position.ToolTip = "Seek with the arrow keys, or click the timeline.";
        AutomationProperties.SetAutomationId(_player, "ReviewPlayer");
        AutomationProperties.SetAutomationId(_still, "ReviewPausedFrame");

        var root = new DockPanel { LastChildFill = true, Margin = new Thickness(16) };
        var headline = new TextBlock
        {
            Text = Path.GetFileName(_path), TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = _path, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(headline, Dock.Top);
        root.Children.Add(headline);
        var controls = new StackPanel();
        DockPanel.SetDock(controls, Dock.Bottom);
        root.Children.Add(controls);
        controls.Children.Add(_position);
        controls.Children.Add(_range);
        var trim = new WrapPanel { Margin = new Thickness(0, 6, 0, 3) };
        trim.Children.Add(_play);
        trim.Children.Add(_start);
        trim.Children.Add(_end);
        trim.Children.Add(_reset);
        controls.Children.Add(trim);
        controls.Children.Add(_status);
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var original = Button("Open original");
        original.Click += (_, _) => OpenOriginal();
        var formats = Button("Convert original…");
        formats.ToolTip = "Open the format converter for the original recording, without this trim.";
        formats.Click += (_, _) => openFormats(_path);
        var close = Button("Close");
        close.Click += (_, _) => Close();
        foreach (var item in new[] { _save, _editFrame, _cancel, original, formats, close }) actions.Children.Add(item);
        controls.Children.Add(actions);
        var picture = new Grid();
        picture.Children.Add(_still);
        picture.Children.Add(_player);
        var media = new Border { Background = Brushes.Black, MinHeight = 80, Child = picture };
        root.Children.Add(media);
        Content = root;
        TesselTheme.Apply(this);
        if (!SystemParameters.HighContrast)
        {
            _save.Background = TesselTheme.Action;
            _save.Foreground = Brushes.White;
        }

        _play.Click += (_, _) => TogglePlayback();
        _start.Click += (_, _) => SetSelection(first: true);
        _end.Click += (_, _) => SetSelection(first: false);
        _reset.Click += (_, _) => { Pause(); _first = 0; _last = _duration; Seek(0); UpdateControls(); };
        _save.Click += async (_, _) => await ChooseExportAsync();
        _editFrame.Click += async (_, _) => await EditFrameAsync();
        _cancel.Click += (_, _) => _export?.Cancel();
        _position.ValueChanged += (_, _) =>
        {
            if (_syncing || _duration <= 0) return;
            double requested = _position.Value;
            if (_playing && (requested < _first || requested >= _last))
            {
                Pause();
                SetTimeline(requested);
            }
            _player.Position = TimeSpan.FromSeconds(requested);
            RequestStill();
            UpdateControls();
        };
        _player.Opened += duration =>
        {
            Pause();
            _duration = duration.TotalSeconds;
            _position.Maximum = Math.Max(0.001, _duration);
            _first = 0;
            _last = _duration;
            if (_duration > 0) Seek(0);
            _status.Text = _duration > 0
                ? (_ffmpeg is null ? "Original saved. FFmpeg is needed to export a trimmed copy." : "Original saved. Mark the start and end to export a separate copy.")
                : "This video cannot be previewed here. Open the original in your player.";
            UpdateControls();
        };
        _player.Failed += message =>
        {
            Pause();
            _duration = 0;
            UpdateControls();
            Log.Warn("Recording preview unavailable: " + message);
            _status.Text = "Windows could not play this recording here. Open the original in your player.";
        };
        _player.Ended += () => { Pause(); if (_duration > 0) Seek(_last); };
        _clock.Tick += (_, _) =>
        {
            if (!_playing) return;
            double position = _player.Position.TotalSeconds;
            if (position >= _last) { Pause(); Seek(_last); return; }
            SetTimeline(position);
            UpdateControls();
        };
        _stillDelay.Tick += async (_, _) =>
        {
            _stillDelay.Stop();
            if (_playing || _closed || _duration <= 0) return;
            var current = new CancellationTokenSource();
            _pendingFrame = current;
            try
            {
                var image = await _player.StillAsync(TimeSpan.FromSeconds(_position.Value), current.Token);
                if (_pendingFrame == current && !current.IsCancellationRequested)
                {
                    _still.Source = image;
                    UpdateControls();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Warn("Could not render a paused frame: " + ex.Message); }
            finally
            {
                if (_pendingFrame == current) _pendingFrame = null;
                current.Dispose();
            }
        };
        Loaded += async (_, _) =>
        {
            try { await _player.LoadFileAsync(_path); RequestStill(); }
            catch (Exception ex)
            {
                Log.Warn("Recording preview unavailable: " + ex.Message);
                _status.Text = "Windows could not open this recording here. Open the original in your player.";
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };
        Closing += (_, e) =>
        {
            if (_export is null) return;
            e.Cancel = true;
            _closeAfterExport = true;
            _export.Cancel();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _export?.Cancel();
            _editingFrame?.Cancel();
            _clock.Stop();
            _stillDelay.Stop();
            _pendingFrame?.Cancel();
            _player.Dispose();
        };
        UpdateControls();
    }

    private static Button Button(string text) => new()
    {
        Content = text, Padding = new Thickness(11, 4, 11, 4), Margin = new Thickness(0, 0, 7, 6)
    };
    private static string Time(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss\.ff");
    private bool Trimmed => _first > 0.001 || _last < _duration - 0.001;

    private void UpdateControls()
    {
        bool preview = _duration > 0 && _export is null && _editingFrame is null;
        _editFrame.IsEnabled = preview && !_playing && _still.Source is not null;
        _position.IsEnabled = preview;
        _play.IsEnabled = preview;
        _start.IsEnabled = preview && _last - _position.Value >= MinClip;
        _end.IsEnabled = preview && _position.Value - _first >= MinClip;
        _reset.IsEnabled = preview && Trimmed;
        _save.IsEnabled = _ffmpeg is not null && preview && Trimmed && _last - _first >= MinClip;
        _cancel.Visibility = _export is null ? Visibility.Collapsed : Visibility.Visible;
        _play.Content = _playing ? "Pause" : "Play clip";
        _range.Text = _duration > 0
            ? $"Position {Time(_position.Value)} of {Time(_duration)}    |    Keep {Time(_first)} to {Time(_last)}"
            : "No preview timeline.";
    }

    private void SetTimeline(double seconds)
    {
        _syncing = true;
        _position.Value = Math.Clamp(seconds, 0, _duration);
        _syncing = false;
    }

    private void Seek(double seconds)
    {
        SetTimeline(seconds);
        _player.Position = TimeSpan.FromSeconds(_position.Value);
        RequestStill();
        UpdateControls();
    }

    private void SetSelection(bool first)
    {
        Pause();
        double point = _position.Value;
        if (first && _last - point >= MinClip) _first = point;
        else if (!first && point - _first >= MinClip) _last = point;
        UpdateControls();
    }

    private void TogglePlayback()
    {
        if (_duration <= 0) return;
        if (_playing) { Pause(); return; }
        if (_position.Value < _first || _position.Value >= _last) Seek(_first);
        _playing = true;
        _stillDelay.Stop();
        _pendingFrame?.Cancel();
        _player.Visibility = Visibility.Visible;
        _player.Play();
        _clock.Start();
        UpdateControls();
    }

    private void Pause()
    {
        _clock.Stop();
        _player.Pause();
        // Use the stopped frame, not the last 40 ms timer sample.
        if (_playing && _duration > 0) SetTimeline(_player.Position.TotalSeconds);
        _player.Visibility = Visibility.Hidden;
        _playing = false;
        RequestStill();
        UpdateControls();
    }

    private void RequestStill()
    {
        if (_playing || _closed || _duration <= 0) return;
        _pendingFrame?.Cancel();
        _still.Source = null;
        _editFrame.IsEnabled = false;
        _stillDelay.Stop();
        _stillDelay.Start();
    }

    private void OpenOriginal()
    {
        Pause();
        try { Process.Start(new ProcessStartInfo(_path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _status.Text = "Could not open the original: " + ex.Message;
        }
    }

    private async Task EditFrameAsync()
    {
        if (!_editFrame.IsEnabled) return;
        var position = TimeSpan.FromSeconds(_position.Value);
        using var request = new CancellationTokenSource();
        _editingFrame = request;
        _status.Text = "Preparing the frame for the screenshot editor.";
        UpdateControls();
        try
        {
            var frame = await _player.StillAsync(position, request.Token, fullResolution: true);
            request.Token.ThrowIfCancellationRequested();
            _status.Text = frame is null
                ? "Could not read this frame. The recording is unchanged."
                : await _openFrameEditor(frame, request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (NotSupportedException ex) { _status.Text = ex.Message; }
        catch (Exception ex)
        {
            Log.Error("Could not edit a recording frame", ex);
            _status.Text = "Could not open this frame in the screenshot editor. The recording is unchanged.";
        }
        finally
        {
            _editingFrame = null;
            if (!_closed) UpdateControls();
        }
    }

    private async Task ChooseExportAsync()
    {
        if (!_save.IsEnabled) return;
        Pause();
        string folder = Path.GetDirectoryName(_path)!;
        string suggested = OutputNaming.UniquePath(
            Path.Combine(folder, Path.GetFileNameWithoutExtension(_path) + "-trimmed.mp4"), Path.Exists);
        var dialog = new SaveFileDialog
        {
            Title = "Export trimmed MP4", Filter = "MP4 video|*.mp4", DefaultExt = ".mp4",
            AddExtension = true, InitialDirectory = folder, FileName = Path.GetFileName(suggested),
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) == true) await ExportTrimmedAsync(dialog.FileName);
    }

    internal async Task ExportTrimmedAsync(string output)
    {
        if (!_save.IsEnabled || _ffmpeg is null) return;
        Pause();
        if (Path.Exists(output))
        {
            _status.Text = "That file already exists. Choose a new name. The original is unchanged.";
            return;
        }
        var export = new CancellationTokenSource();
        _export = export;
        _status.Text = "Exporting the trimmed copy…";
        UpdateControls();
        try
        {
            await RecordingClipExport.SaveAsync(_ffmpeg, _path, output,
                TimeSpan.FromSeconds(_first), TimeSpan.FromSeconds(_last), export.Token);
            _status.Text = $"Exported {Path.GetFileName(output)}. The original is unchanged.";
            // A library/notification failure must not turn a successful publish
            // into a misleading encoder failure or invite a second export.
            try { _onExport(output); }
            catch (Exception ex)
            {
                Log.Error("Trimmed recording saved but notification failed", ex);
                _status.Text += " The library notification could not be updated.";
            }
        }
        catch (OperationCanceledException) { _status.Text = "Export cancelled. The original is unchanged."; }
        catch (Exception ex)
        {
            Log.Error("Trim export failed", ex);
            _status.Text = "Could not export the clip. The original is unchanged. " + ex.Message;
        }
        finally
        {
            _export = null;
            export.Dispose();
            if (!_closed)
            {
                if (_closeAfterExport) Close();
                else UpdateControls();
            }
        }
    }
}
