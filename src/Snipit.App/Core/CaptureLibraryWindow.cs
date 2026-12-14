using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

internal sealed class CaptureLibraryWindow : Window
{
    private const int MaxOcrImages = 100;
    private readonly CaptureLibrary _catalog;
    private readonly string _output;
    private readonly Action<LibraryEntry> _open;
    private readonly TextBox _query = new() { MinWidth = 190, MaxLength = 120, ToolTip = "Search capture names and your saved tags." };
    private readonly ComboBox _kind = new() { MinWidth = 125, ToolTip = "Show one kind of capture." };
    private readonly ComboBox _sort = new() { MinWidth = 100, ToolTip = "Choose how the captures are ordered." };
    private readonly ListBox _results = new() { DisplayMemberPath = nameof(LibraryEntry.DisplayName) };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBox _tags = new() { MaxLength = 480, ToolTip = "Separate tags with commas. Leave empty to remove tags." };
    private readonly Image _preview = new() { MaxHeight = 220, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Button _openButton = new() { Content = "Open", IsEnabled = false };
    private readonly Button _saveTags = new() { Content = "Save tags", IsEnabled = false };
    private readonly Button _readText = new() { Content = "Search image text", ToolTip = "Read recent images on this PC only. Snipit does not save the text." };
    private readonly Button _refresh = new() { Content = "Refresh" };
    private IReadOnlyList<LibraryEntry> _entries = [];
    private HashSet<string>? _foundText;
    private CancellationTokenSource? _reading;
    private int _previewRevision;
    private bool _closed;

    public CaptureLibraryWindow(CaptureLibrary catalog, string output, Action<LibraryEntry> open, Action openFolder)
    {
        _catalog = catalog;
        _output = output;
        _open = open;
        Title = "Capture Library";
        Width = 850; Height = 555; MinWidth = 580; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        AutomationProperties.SetName(this, Title);

        var root = new DockPanel { Margin = new Thickness(14) };
        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        AddFilter(filters, "Search", _query);
        AutomationProperties.SetName(_query, "Search captures");
        AddFilter(filters, "Type", _kind);
        AddFilter(filters, "Sort", _sort);
        _refresh.Margin = new Thickness(0, 0, 6, 0);
        filters.Children.Add(_refresh);
        filters.Children.Add(_readText);
        var folderButton = new Button { Content = "Open output folder", Margin = new Thickness(6, 0, 0, 0) };
        folderButton.Click += (_, _) => openFolder();
        filters.Children.Add(folderButton);
        DockPanel.SetDock(filters, Dock.Top);
        root.Children.Add(filters);
        DockPanel.SetDock(_status, Dock.Bottom);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        root.Children.Add(_status);
        var actions = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        actions.Children.Add(_preview);
        actions.Children.Add(_details);
        actions.Children.Add(_openButton);
        actions.Children.Add(new TextBlock { Text = "Tags (separate with commas)", Margin = new Thickness(0, 8, 0, 2) });
        AutomationProperties.SetName(_tags, "Capture tags");
        actions.Children.Add(_tags);
        actions.Children.Add(_saveTags);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        Grid.SetColumn(actions, 1);
        AutomationProperties.SetName(_results, "Capture results");
        columns.Children.Add(_results);
        columns.Children.Add(actions);
        root.Children.Add(columns);
        Content = root;

        _kind.ItemsSource = new[] { "All captures", "Images", "Recordings", "PDF files", "Frame folders", "Projects" };
        _sort.ItemsSource = new[] { "Newest first", "Oldest first", "Name" };
        _kind.SelectedIndex = _sort.SelectedIndex = 0;
        _kind.SelectionChanged += (_, _) => ApplyFilter();
        _sort.SelectionChanged += (_, _) => ApplyFilter();
        _query.TextChanged += (_, _) => { _reading?.Cancel(); _foundText = null; ApplyFilter(); };
        _results.SelectionChanged += (_, _) => _ = ShowDetailsAsync();
        _results.MouseDoubleClick += (_, _) => OpenSelection();
        _results.KeyDown += (_, e) => { if (e.Key == Key.Enter) { OpenSelection(); e.Handled = true; } };
        _openButton.Click += (_, _) => OpenSelection();
        _refresh.Click += (_, _) => _ = RefreshAsync();
        _saveTags.Click += (_, _) => _ = SaveTagsAsync();
        _readText.Click += (_, _) => _ = FindTextAsync();
        Loaded += async (_, _) => { TesselTheme.Apply(this); await RefreshAsync(); _query.Focus(); };
        Closed += (_, _) => { _closed = true; _reading?.Cancel(); _previewRevision++; };
    }

    private static void AddFilter(Panel parent, string name, Control field)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 3) };
        var label = new TextBlock { Text = name, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(field, name);
        group.Children.Add(label);
        group.Children.Add(field);
        parent.Children.Add(group);
    }

    private async Task RefreshAsync()
    {
        _reading?.Cancel();
        _refresh.IsEnabled = false;
        try
        {
            var entries = await Task.Run(() => _catalog.List(_output));
            if (_closed) return;
            _entries = entries;
            _foundText = null;
            ApplyFilter();
        }
        catch (Exception ex) { SetError("Could not read the capture library.", ex); }
        finally { _refresh.IsEnabled = true; }
    }

    private void ApplyFilter()
    {
        var selected = _results.SelectedItem as LibraryEntry;
        string query = _query.Text.Trim();
        var entries = _entries.Where(e => (_kind.SelectedIndex <= 0 || _kind.SelectedIndex == (int)e.Kind + 1)
            && (query.Length == 0 || CaptureLibrary.Matches(e, query) || _foundText?.Contains(e.Path) == true));
        var rows = (_sort.SelectedIndex switch
        {
            1 => entries.OrderBy(e => e.SavedAt),
            2 => entries.OrderBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => entries.OrderByDescending(e => e.SavedAt),
        }).ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        _results.ItemsSource = rows;
        if (selected is not null) _results.SelectedItem = rows.FirstOrDefault(e => e.Path == selected.Path);
        _status.Text = rows.Length == 0 ? "No matching captures." : $"{rows.Length} capture(s).";
    }

    private void OpenSelection()
    {
        if (_results.SelectedItem is LibraryEntry item) _open(item);
    }

    private async Task SaveTagsAsync()
    {
        if (_results.SelectedItem is not LibraryEntry entry) return;
        string tags = _tags.Text;
        try
        {
            await Task.Run(() => _catalog.SetTags(entry, tags));
            await RefreshAsync();
            if (!_closed) _status.Text = "Tags saved.";
        }
        catch (ArgumentException ex) { _status.Text = ex.Message; }
        catch (Exception ex) { SetError("Could not save tags. The image was not changed.", ex); }
    }

    private async Task ShowDetailsAsync()
    {
        int rev = ++_previewRevision;
        _preview.Source = null;
        var entry = _results.SelectedItem as LibraryEntry;
        _openButton.IsEnabled = _saveTags.IsEnabled = entry is not null;
        _tags.Text = entry is null ? "" : string.Join(", ", entry.Tags);
        _details.Text = entry is null ? "" : $"{entry.SavedAt.ToLocalTime():g}\n{entry.Path}";
        if (entry?.Kind != LibraryKind.Image) return;
        try
        {
            var preview = await Task.Run(() => LoadForPreview(entry.Path, 300));
            if (!_closed && rev == _previewRevision) _preview.Source = preview;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_closed && rev == _previewRevision) _details.Text += "\nPreview not available.";
        }
    }

    private async Task FindTextAsync()
    {
        if (_reading is not null) { _reading.Cancel(); return; }
        string query = _query.Text.Trim();
        if (query.Length == 0) { _status.Text = "Enter the text to find."; return; }
        var images = _entries.Where(e => e.Kind == LibraryKind.Image).Take(MaxOcrImages).ToArray();
        if (images.Length == 0) { _status.Text = "There are no images to search."; return; }
        using var cts = new CancellationTokenSource();
        _reading = cts;
        _readText.Content = "Cancel text search";
        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int unread = 0;
        try
        {
            for (int i = 0; i < images.Length; i++)
            {
                cts.Token.ThrowIfCancellationRequested();
                _status.Text = $"Checking image {i + 1} of {images.Length}…";
                var entry = images[i];
                try
                {
                    var bitmap = await Task.Run(() => LoadForPreview(entry.Path, 0), cts.Token);
                    var result = await OcrService.RecognizeRoutedAsync(bitmap);
                    cts.Token.ThrowIfCancellationRequested();
                    if (result.Attempt.Words is not { } words) { unread++; continue; }
                    if (OcrText.Assemble(words).Contains(query, StringComparison.OrdinalIgnoreCase)) matches.Add(entry.Path);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { unread++; }
            }
            _foundText = matches;
            ApplyFilter();
            _status.Text += $" Searched the {images.Length} most recent images. {unread} could not be read.";
        }
        catch (OperationCanceledException) { if (!_closed) ApplyFilter(); }
        finally { _reading = null; if (!_closed) _readText.Content = "Search image text"; }
    }

    private static BitmapSource LoadForPreview(string path, int width)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (width > 0) image.DecodePixelWidth = width;
        image.StreamSource = file;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void SetError(string message, Exception ex)
    {
        Log.Warn(message + " " + ex.Message);
        if (!_closed) _status.Text = message;
    }
}
