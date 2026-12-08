using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// FFmpeg export dialog: pick a recording or GIF, pick a preset (Core
/// FfmpegPlan — the LGPL-safe matrix), and convert. A custom-arguments mode
/// covers anything a user-supplied FFmpeg build can do. Runs headless and
/// reports FFmpeg's own log tail on failure.
/// </summary>
internal sealed class ExportWindow : Window
{
    private readonly Preferences _prefs;
    private readonly Action<string, string, string?> _notify;
    private readonly TextBox _file = new();
    private readonly ComboBox _preset = new();
    private readonly TextBox _out = new();
    private readonly CheckBox _customMode = new() { Content = "Custom arguments" };
    private readonly TextBox _customArgs = new();
    private readonly Button _run = new() { Content = "Export", Padding = new Thickness(14, 3, 14, 3) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = TesselTheme.Muted };
    private CancellationTokenSource? _cts;
    /// <summary>Export button while a conversion runs; it cancels instead of starting a second one.</summary>
    private Button? _cancel;

    public ExportWindow(string? initialFile, Preferences prefs, Action<string, string, string?> notify)
    {
        _prefs = prefs;
        _notify = notify;
        Title = "Export with FFmpeg";
        Width = 560;
        Height = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        ResizeMode = ResizeMode.NoResize;

        _file.Text = initialFile ?? "";
        _file.ToolTip = "The recording or GIF to convert.";
        foreach (var p in FfmpegPlan.Presets) _preset.Items.Add(p.Label);
        _preset.SelectedIndex = 0;
        // A preselected file fills in its output path; without one, the paths stay blank until a
        // file is picked, and Export says what is missing instead of running on an empty path.
        _preset.SelectionChanged += (_, _) => RefreshOut();
        _preset.ToolTip = "What to make. The bundled FFmpeg is an LGPL build: no libx264, so H.264 uses Windows' own encoder.";
        _out.ToolTip = "Where the converted file goes. An existing name gets a -1, -2 suffix instead of overwriting.";
        _customArgs.ToolTip = "Full argument template with %in% and %out% placeholders, e.g. -i %in% -c:v libx264 -y %out% (for a user-supplied FFmpeg that has it).";
        _customArgs.IsEnabled = false;
        _customMode.Checked += (_, _) => { _customArgs.IsEnabled = true; _preset.IsEnabled = false; };
        _customMode.Unchecked += (_, _) => { _customArgs.IsEnabled = false; _preset.IsEnabled = true; };
        _file.TextChanged += (_, _) => RefreshOut();

        var browse = new Button { Content = "Browse…", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = "Media files|*.mp4;*.gif;*.mkv;*.webm;*.mp3;*.m4a|All files|*.*" };
            if (dlg.ShowDialog(this) == true)
            {
                _fileFromBrowse = true;   // a browsed file always gets its suggested output path
                _file.Text = dlg.FileName;
                _fileFromBrowse = false;
            }
        };
        var fileRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        fileRow.Children.Add(browse);
        fileRow.Children.Add(_file);

        _run.Click += async (_, _) => await RunAsync();
        _cancel = new Button { Content = "Cancel export", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed, ToolTip = "Stop the running conversion (the partial output is discarded)." };
        _cancel.Click += (_, _) => _cts?.Cancel();
        var close = new Button { Content = "Close", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(_run);
        buttons.Children.Add(_cancel!);
        buttons.Children.Add(close);

        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0;
        void Add(string label, UIElement c)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, Margin = new Thickness(0, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(l, row); Grid.SetRow(c, row); Grid.SetColumn(c, 1);
            grid.Children.Add(l); grid.Children.Add(c); row++;
        }
        Add("File", fileRow);
        Add("Preset", _preset);
        Add("", _customMode);
        Add("Arguments", _customArgs);
        Add("Output", _out);
        Add("", _status);
        Add("", buttons);
        RefreshOut();   // fill the output path from a preselected file as soon as the fields exist
        Content = grid;
        TesselTheme.Apply(this);
        // The dialog's one action is the export: paint it with the action family
        // (the theme gives every Button the neutral style when it is applied).
        if (!SystemParameters.HighContrast)
        {
            _run.Background = TesselTheme.Action;
            _run.Foreground = System.Windows.Media.Brushes.White;
        }
        Closed += (_, _) => _cts?.Cancel();
        RefreshOut();
        _status.Text = FfmpegLocator.Find(_prefs) is null
            ? "FFmpeg not found: the bundled copy is missing and no override path is set in Settings."
            : "Ready.";
    }

    private void SetRunning(bool running)
    {
        _run.IsEnabled = !running;
        _file.IsEnabled = !running;
        _preset.IsEnabled = !running && _customMode.IsChecked != true;
        _customMode.IsEnabled = !running;
        _out.IsEnabled = !running;
        if (_cancel is not null) _cancel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A cancelled or failed conversion leaves no half-written file behind for the user to find.</summary>
    private static void DiscardPartial(string output)
    {
        try { if (File.Exists(output)) File.Delete(output); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Could not remove the partial export " + output + ": " + ex.Message); }
    }

    private void RefreshOut()
    {
        // Never overwrite a path the user typed themselves: only fill the field while it still
        // holds what the dialog put there (or nothing). A browse that lands on a *different*
        // file must replace a suggestion made for the previous one.
        string current = _out.Text.Trim();
        if (current.Length > 0 && !_lastSuggested.Contains(current, StringComparer.OrdinalIgnoreCase) && !_fileFromBrowse) return;
        if (_preset.SelectedIndex < 0 || string.IsNullOrWhiteSpace(_file.Text)) { _out.Text = ""; return; }
        var preset = FfmpegPlan.Presets[_preset.SelectedIndex];
        string suggested = FfmpegPlan.DefaultOutputPath(preset, _file.Text.Trim());
        _lastSuggested.Add(suggested);
        _out.Text = suggested;
    }

    /// <summary>Every path the dialog has suggested, so a hand-typed output is never replaced.</summary>
    private readonly List<string> _lastSuggested = [];
    private bool _fileFromBrowse;

    private async Task RunAsync()
    {
        string input = _file.Text.Trim();
        if (!File.Exists(input)) { _status.Text = "Pick an existing file first."; return; }
        string? ffmpeg = FfmpegLocator.Find(_prefs);
        if (ffmpeg is null) { _status.Text = "FFmpeg not found: the bundled copy is missing and no override path is set in Settings."; return; }
        string output = OutputNaming.UniquePath(_out.Text.Trim(), File.Exists);
        string[] args;
        if (_customMode.IsChecked == true)
        {
            args = FfmpegPlan.ParseCustomArgs(_customArgs.Text, input, output);
            if (args.Length == 0 || !args.Any(a => a == output)) { _status.Text = "The custom arguments must produce the output file — include %out%."; return; }
        }
        else
        {
            var preset = FfmpegPlan.Presets[Math.Max(0, _preset.SelectedIndex)];
            if (!FfmpegPlan.TryBuildArgs(preset.Name, input, output, out args)) { _status.Text = "Unknown preset."; return; }
        }
        SetRunning(true);
        _status.Text = "Exporting…";
        _cts = new CancellationTokenSource();
        try
        {
            var (exit, tail) = await FfmpegExport.RunAsync(ffmpeg, args, _cts.Token);
            if (exit == 0 && File.Exists(output))
            {
                _status.Text = "Done: " + output;
                _notify("Export finished", Path.GetFileName(output), output);
            }
            else _status.Text = "FFmpeg failed (exit " + exit + "). Last log lines:\n" + tail;
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Export cancelled.";
            DiscardPartial(output);
        }
        catch (Exception ex) { _status.Text = "Could not run FFmpeg: " + ex.Message; DiscardPartial(output); }
        finally { SetRunning(false); _cts?.Dispose(); _cts = null; }
    }
}
