using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>
/// The viewer and editor. It shows a capture, its metadata and capture details, and hands
/// it where it belongs: clipboard, file, external editor, Explorer, a pinned overlay. On
/// top of the capture it edits: annotation tools (pen, arrow, line, shapes, highlight,
/// text, numbered steps, callouts) and privacy tools (blur, mosaic) render as vector
/// shapes over the base image, pixel tools bake into it, both behind a bounded undo
/// stack. Saving or copying flattens annotations into the pixels at native resolution.
/// The auto-effect, redaction and recognised-text-on-clipboard are baked into the capture
/// by the capture pipeline before this window is ever shown.
/// </summary>
internal sealed class EditorWindow : Window
{
    private enum EditTool { None, Pen, Arrow, Line, Rect, Ellipse, Highlight, Text, Step, Callout, Blur, Pixelate }

    private static readonly string[] Palette = { "#E5484D", "#F76B15", "#F2CC39", "#46A758", "#2D9CFF", "#FFFFFF", "#111111" };

    private readonly Preferences _prefs;
    private readonly Action _persist;
    private readonly Action<string, string, string?> _notify;
    private readonly CaptureMeta _meta;
    private readonly Image _image = new();
    private readonly AnnotationCanvas _annotation = new();
    private readonly Grid _canvasHost = new() { Background = Brushes.Transparent };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4, 8, 4) };
    private readonly Button _openFolder = new() { Content = "Open folder", Visibility = Visibility.Collapsed, Margin = new Thickness(4, 0, 4, 0), ToolTip = "Show the saved file in Explorer." };
    private readonly Button _copyPath = new() { Content = "Copy path", Visibility = Visibility.Collapsed, Margin = new Thickness(4, 0, 4, 0), ToolTip = "Copy the saved file's full path to the clipboard." };
    private readonly EditorChrome _chrome = new(SystemParameters.HighContrast);
    private readonly Dictionary<EditTool, Button> _toolButtons = new();
    private readonly List<Border> _swatches = new();
    private Button _undoBtn = new(), _redoBtn = new();
    private readonly ComboBox _widthBox = new() { Width = 54, Height = 24, ToolTip = "Stroke width — also sets text size and privacy strength.", Tag = EditorChrome.Keep };

    private EditSession _session;
    private EditTool _tool = EditTool.None;
    private string _color = Palette[0];
    private double _width = 4;
    private EditShape? _live;
    private List<double>? _penPoints;
    private TextBox? _textBox;
    private EditShape? _pendingCallout;
    private Point _textBoxAnchor;
    private string? _savedPath;

    public EditorWindow(CaptureResult cap, CaptureMeta meta, int monitorCount, int delay, Preferences prefs, Action persist, Action<string, string, string?> notify)
    {
        _prefs = prefs; _persist = persist; _notify = notify; _meta = meta;
        Title = "Snipit";
        Width = 1180; Height = 720; MinWidth = 920; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        System.Windows.Automation.AutomationProperties.SetName(this, "Snipit viewer");

        _session = new EditSession(cap.Image);
        _session.Changed += RefreshFromSession;

        var toolbar = BuildToolbar();
        var tools = BuildTools();
        var root = new DockPanel();
        root.Children.Add(toolbar); DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(tools); DockPanel.SetDock(tools, Dock.Top);
        Background = _chrome.CanvasBg; Foreground = _chrome.Ink; FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
        _status.Foreground = _chrome.Muted; _status.Tag = EditorChrome.Keep;
        foreach (var sb in new[] { _openFolder, _copyPath }) { sb.Template = _chrome.ChipTemplate; sb.Foreground = _chrome.Ink; sb.Tag = EditorChrome.Keep; sb.Height = 22; }
        var statusBar = new DockPanel { Background = _chrome.Surface };
        var statusButtons = new StackPanel { Orientation = Orientation.Horizontal };
        statusButtons.Children.Add(_openFolder); statusButtons.Children.Add(_copyPath);
        DockPanel.SetDock(statusButtons, Dock.Right);
        statusBar.Children.Add(statusButtons); statusBar.Children.Add(_status);
        var statusEdge = new Border { BorderBrush = _chrome.Edge, BorderThickness = new Thickness(0, 1, 0, 0), Child = statusBar };
        DockPanel.SetDock(statusEdge, Dock.Bottom);
        root.Children.Add(statusEdge);
        var side = BuildMetaPanel(cap, meta, monitorCount, delay);
        DockPanel.SetDock(side, Dock.Right);
        root.Children.Add(side);
        _canvasHost.Children.Add(_image);
        _canvasHost.Children.Add(_annotation);
        root.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = _canvasHost, Margin = new Thickness(8), Focusable = false });
        root.Background = _chrome.CanvasBg;
        Content = root;
        if (!SystemParameters.HighContrast) Loaded += (_, _) => TesselTheme.Apply(this);
        else { Background = _chrome.CanvasBg; Foreground = _chrome.Ink; }

        _image.Source = _session.BaseBitmap;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);
        _annotation.SetShapes(_session.Shapes);

        _openFolder.Click += (_, _) => { if (_savedPath is not null) Process.Start("explorer.exe", $"/select,\"{_savedPath}\""); };
        _copyPath.Click += (_, _) => { if (_savedPath is not null) { try { Clipboard.SetText(_savedPath); _status.Text = "Path copied."; } catch (Exception) { _status.Text = "Clipboard busy."; } } };

        _canvasHost.MouseLeftButtonDown += OnCanvasDown;
        _canvasHost.MouseMove += OnCanvasMove;
        _canvasHost.MouseLeftButtonUp += OnCanvasUp;
        _canvasHost.MouseRightButtonDown += (_, e) => { CancelText(); CancelLive(); e.Handled = true; };

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => Save()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopyImage(Current())));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Copy, Key.C, ModifierKeys.Control));
        PreviewKeyDown += OnPreviewKey;

        RefreshFromSession();
        _status.Text = meta.Mode + (cap.HasGaps ? " · monitor layout has gaps (matte fill)" : "")
            + " — pick a tool to annotate; Save flattens the edits into the image.";
    }

    // ---- UI construction -----------------------------------------------------------------------

    private UIElement BuildToolbar()
    {
        var postActions = new StackPanel { Orientation = Orientation.Horizontal };
        Button Add(string label, string icon, string tip, Action a)
        {
            var b = _chrome.ActionCell(label, icon, tip); b.Click += (_, _) => a(); postActions.Children.Add(b);
            return b;
        }
        Add("Copy", "copy", "Copy the capture with its annotations to the clipboard. Key: Ctrl+C.", () => CopyImage(Current()));
        _undoBtn = Add("Undo", "undo", "Undo the last edit. Key: Ctrl+Z.", () => _session.Undo());
        _redoBtn = Add("Redo", "redo", "Redo an undone edit. Key: Ctrl+Y.", () => _session.Redo());
        Add("Pin", "pin", "Pin this capture to the screen, always on top, like a sticky note.", PinCurrent);
        if (!string.IsNullOrWhiteSpace(_prefs.ExternalEditorPath))
            Add("Open in editor", "external", "Save, then open the capture in the external editor set in Settings.", () => OpenExternal());
        Add("Reveal", "folder", "Save if needed, then show the capture in Explorer.", () => Reveal());
        var save = _chrome.SaveButton("Save to the output folder, annotations flattened in."); save.Click += (_, _) => Save(); postActions.Children.Add(save);
        var bar = new Border { Background = _chrome.Bar, BorderBrush = _chrome.Edge, BorderThickness = new Thickness(0, 0, 0, 1), Child = postActions };
        return bar;
    }

    private UIElement BuildTools()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Background = _chrome.Surface };
        void Tool(string label, EditTool tool, string tip)
        {
            var b = new Button
            {
                Content = label, Height = 24, MinWidth = 44, Margin = new Thickness(2, 3, 2, 3), FontSize = 11,
                ToolTip = tip, Tag = EditorChrome.Keep, Foreground = _chrome.Ink, Template = _chrome.ChipTemplate,
            };
            b.Click += (_, _) => SetTool(_tool == tool ? EditTool.None : tool);
            _toolButtons[tool] = b;
            bar.Children.Add(b);
        }
        Tool("Arrow", EditTool.Arrow, "Arrow: drag from tail to head.");
        Tool("Line", EditTool.Line, "Line: drag.");
        Tool("Box", EditTool.Rect, "Rectangle outline: drag.");
        Tool("Oval", EditTool.Ellipse, "Ellipse outline: drag.");
        Tool("Pen", EditTool.Pen, "Freehand pen: drag.");
        Tool("Mark", EditTool.Highlight, "Highlighter: drag a translucent marker over the area.");
        Tool("Text", EditTool.Text, "Text: click, type, press Enter. Emojis work too.");
        Tool("Step 1", EditTool.Step, "Numbered step: click to place the next number.");
        Tool("Note", EditTool.Callout, "Callout: drag from the point you are describing to where the label should sit, then type.");
        Tool("Blur", EditTool.Blur, "Privacy: drag a rectangle to blur it.");
        Tool("Mosaic", EditTool.Pixelate, "Privacy: drag a rectangle to pixelate it.");

        foreach (var hex in Palette)
        {
            var swatch = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(3), Margin = new Thickness(6, 0, 6, 0),
                Background = Brush(hex), Cursor = Cursors.Hand, Tag = hex,
                ToolTip = "Annotation colour.",
                BorderBrush = hex == _color ? Brushes.White : _chrome.Edge,
                BorderThickness = hex == _color ? new Thickness(2) : new Thickness(1),
            };
            var captured = hex;
            swatch.MouseDown += (_, _) => SetColor(captured);
            _swatches.Add(swatch);
            bar.Children.Add(swatch);
        }

        _widthBox.ItemsSource = new List<double> { 1, 2, 4, 6, 8, 12 };
        _widthBox.SelectedItem = _width;
        _widthBox.SelectionChanged += (_, _) => { if (_widthBox.SelectedItem is double d) _width = d; };
        bar.Children.Add(_widthBox);

        return new Border { Background = _chrome.Surface, BorderBrush = _chrome.Edge, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
    }

    private UIElement BuildMetaPanel(CaptureResult cap, CaptureMeta m, int monitors, int delay)
    {
        var lines = new List<string>
        {
            $"Mode: {m.Mode}",
            $"Size: {cap.Image.PixelWidth} × {cap.Image.PixelHeight} px",
            $"Rect (physical px): {cap.Rect}",
            $"Monitors in layout: {monitors}",
            $"Delay used: {(delay > 0 ? delay + " s" : "none")}",
        };
        if (m.App is not null) lines.Add($"App: {m.App}");
        if (m.ControlType is not null) lines.Add($"UIA type: {m.ControlType}");
        if (!string.IsNullOrEmpty(m.ElementName)) lines.Add($"Name: {m.ElementName}");
        if (!string.IsNullOrEmpty(m.AutomationId)) lines.Add($"AutomationId: {m.AutomationId}");
        if (!string.IsNullOrEmpty(m.ClassName)) lines.Add($"Class: {m.ClassName}");
        if (!string.IsNullOrEmpty(m.UiaPath)) lines.Add($"Path: {m.UiaPath}");
        var tb = new TextBox
        {
            Text = string.Join(Environment.NewLine, lines), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = _chrome.Ink, Margin = new Thickness(8), Tag = EditorChrome.Keep,
            ToolTip = "Capture metadata, handy for bug reports. Select and copy as needed.",
        };
        System.Windows.Automation.AutomationProperties.SetName(tb, "Capture metadata");
        return new Border { Width = 260, Background = _chrome.Surface, BorderBrush = _chrome.Edge, BorderThickness = new Thickness(1, 0, 0, 0), Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = tb } };
    }

    // ---- tools ---------------------------------------------------------------------------------

    private void SetTool(EditTool tool)
    {
        CancelText();
        CancelLive();
        _tool = tool;
        foreach (var (t, b) in _toolButtons)
        {
            bool sel = t == tool;
            b.FontWeight = sel ? FontWeights.Bold : FontWeights.Normal;
            b.Background = sel ? _chrome.CanvasBg : null;
        }
        if (tool != EditTool.None) _status.Text = ToolStatus(tool);
    }

    private static string ToolStatus(EditTool tool) => tool switch
    {
        EditTool.Pen => "Pen: drag to draw freehand.",
        EditTool.Arrow => "Arrow: drag from tail to head.",
        EditTool.Line => "Line: drag.",
        EditTool.Rect => "Rectangle: drag.",
        EditTool.Ellipse => "Ellipse: drag.",
        EditTool.Highlight => "Highlighter: drag over the area.",
        EditTool.Text => "Text: click, type, press Enter (Esc cancels).",
        EditTool.Step => "Numbered step: click to place the next number.",
        EditTool.Callout => "Callout: drag from the described point to the label spot, then type.",
        EditTool.Blur => "Blur: drag a rectangle.",
        EditTool.Pixelate => "Mosaic: drag a rectangle.",
        _ => "Pointer: the capture is shown as captured.",
    };

    private void SetColor(string hex)
    {
        _color = hex;
        foreach (var s in _swatches)
        {
            bool sel = s.Tag as string == hex;
            s.BorderBrush = sel ? Brushes.White : _chrome.Edge;
            s.BorderThickness = sel ? new Thickness(2) : new Thickness(1);
        }
    }

    private static Brush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    // ---- interaction ---------------------------------------------------------------------------

    private void OnCanvasDown(object sender, MouseButtonEventArgs e)
    {
        if (_textBox is not null) { CommitText(); return; }
        if (_tool == EditTool.None) return;
        var pt = e.GetPosition(_annotation);
        switch (_tool)
        {
            case EditTool.Step:
                _session.Add(new EditShape(EditShapeKind.Step, pt.X, pt.Y, pt.X, pt.Y, _color, _width, Number: _session.NextStep));
                return;
            case EditTool.Text:
                OpenTextEditor(pt, null);
                return;
            case EditTool.Pen:
                _penPoints = new List<double> { pt.X, pt.Y };
                _live = new EditShape(EditShapeKind.Pen, pt.X, pt.Y, pt.X, pt.Y, _color, _width, _penPoints.ToArray());
                break;
            case EditTool.Blur:
            case EditTool.Pixelate:
                _live = new EditShape(EditShapeKind.Rectangle, pt.X, pt.Y, pt.X, pt.Y, _color, 1);
                break;
            default:
                _live = new EditShape(KindOf(_tool), pt.X, pt.Y, pt.X, pt.Y, _color, _width);
                break;
        }
        _annotation.CaptureMouse();
        _annotation.SetLive(_live);
    }

    private void OnCanvasMove(object sender, MouseEventArgs e)
    {
        if (_live is null || _tool == EditTool.None) return;
        var pt = e.GetPosition(_annotation);
        if (_tool == EditTool.Pen && _penPoints is not null)
        {
            _penPoints.Add(pt.X);
            _penPoints.Add(pt.Y);
            _live = _live with { Points = _penPoints.ToArray(), X2 = pt.X, Y2 = pt.Y };
        }
        else
        {
            _live = _live with { X2 = pt.X, Y2 = pt.Y };
        }
        _annotation.SetLive(_live);
    }

    private void OnCanvasUp(object sender, MouseButtonEventArgs e)
    {
        if (_live is null) return;
        if (_annotation.IsMouseCaptured) _annotation.ReleaseMouseCapture();
        var pt = e.GetPosition(_annotation);
        var live = _live with { X2 = pt.X, Y2 = pt.Y };
        CancelLive();
        var bounds = live.Bounds();
        switch (_tool)
        {
            case EditTool.Pen:
                if ((live.Points?.Length ?? 0) >= 4) _session.Add(live);
                return;
            case EditTool.Blur or EditTool.Pixelate:
                if (bounds.Width >= 4 && bounds.Height >= 4)
                {
                    if (_tool == EditTool.Blur) _session.ApplyBlur(bounds, Math.Max(2, (int)_width * 3));
                    else _session.ApplyPixelate(bounds, Math.Max(4, (int)_width * 4));
                    _status.Text = _tool == EditTool.Blur ? "Region blurred." : "Region pixelated.";
                }
                return;
            case EditTool.Callout:
                if (bounds.Width >= 2 || bounds.Height >= 2) OpenTextEditor(new Point(live.X2, live.Y2), live);
                return;
            default:
                if (bounds.Width < 2 && bounds.Height < 2) return;
                _session.Add(live);
                return;
        }
    }

    private static EditShapeKind KindOf(EditTool tool) => tool switch
    {
        EditTool.Arrow => EditShapeKind.Arrow,
        EditTool.Line => EditShapeKind.Line,
        EditTool.Rect => EditShapeKind.Rectangle,
        EditTool.Ellipse => EditShapeKind.Ellipse,
        EditTool.Highlight => EditShapeKind.Highlight,
        _ => EditShapeKind.Line,
    };

    private void CancelLive()
    {
        if (_annotation.IsMouseCaptured) _annotation.ReleaseMouseCapture();
        _live = null;
        _penPoints = null;
        _annotation.SetLive(null);
    }

    private void OpenTextEditor(Point at, EditShape? callout)
    {
        if (_textBox is not null) CommitText();
        var box = new TextBox
        {
            Text = callout is null ? "" : "Note",
            MinWidth = 140, FontSize = 14, Foreground = Brushes.Black, Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(at.X, at.Y, 0, 0), Tag = EditorChrome.Keep,
            ToolTip = "Type the annotation, then press Enter. Emojis work too.",
        };
        _textBox = box;
        _pendingCallout = callout;
        _textBoxAnchor = at;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { CommitText(); e.Handled = true; }
            else if (e.Key == Key.Escape) { CancelText(); e.Handled = true; }
        };
        box.LostFocus += (_, _) => CommitText();
        _canvasHost.Children.Add(box);
        box.Focus();
        _status.Text = "Type the text, press Enter to place it (Esc cancels).";
    }

    private void CommitText()
    {
        var box = _textBox;
        if (box is null) return;
        _textBox = null;
        string text = box.Text;
        var anchor = _textBoxAnchor;
        var callout = _pendingCallout;
        _pendingCallout = null;
        _canvasHost.Children.Remove(box);
        if (string.IsNullOrWhiteSpace(text)) return;
        _session.Add(callout is not null
            ? callout with { Text = text }
            : new EditShape(EditShapeKind.Text, anchor.X, anchor.Y, anchor.X, anchor.Y, _color, _width, Text: text));
    }

    private void CancelText()
    {
        var box = _textBox;
        if (box is null) return;
        _textBox = null;
        _pendingCallout = null;
        _canvasHost.Children.Remove(box);
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_textBox is not null) { CancelText(); e.Handled = true; return; }
            if (_live is not null) { CancelLive(); e.Handled = true; return; }
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) _session.Redo(); else _session.Undo();
            e.Handled = true;
        }
        else if (e.Key == Key.Y && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            _session.Redo();
            e.Handled = true;
        }
    }

    private void RefreshFromSession()
    {
        _image.Source = _session.BaseBitmap;
        _annotation.SetShapes(_session.Shapes);
        _undoBtn.IsEnabled = _session.CanUndo;
        _redoBtn.IsEnabled = _session.CanRedo;
    }

    // ---- actions -------------------------------------------------------------------------------

    /// <summary>The image as it would be saved: base pixels with every annotation flattened in.</summary>
    private BitmapSource Current()
    {
        try { return _session.Flatten(); }
        catch (Exception ex)
        {
            Log.Error("Flattening the annotations failed", ex);
            _status.Text = "Could not compose the edits: " + ex.Message;
            return _session.BaseBitmap;
        }
    }

    private void PinCurrent()
    {
        try
        {
            new PinWindow(Current(), "Snipit — pinned").Show();
            _status.Text = "Pinned to the screen. Drag to move, wheel to resize, ✕ or Esc to unpin.";
        }
        catch (Exception ex)
        {
            Log.Error("Pinning failed", ex);
            _status.Text = "Could not pin the capture: " + ex.Message;
        }
    }

    private void OpenExternal()
    {
        if (_savedPath is null) Save();
        if (_savedPath is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(_prefs.ExternalEditorPath.Trim()) { Arguments = WorkflowPlan.QuoteArg(_savedPath), UseShellExecute = true });
            _status.Text = "Opened in the external editor.";
        }
        catch (Exception ex) { Log.Error("External editor failed", ex); _status.Text = "Could not start the external editor: " + ex.Message; }
    }

    private void Reveal()
    {
        if (_savedPath is null) Save();
        if (_savedPath is not null) Process.Start("explorer.exe", $"/select,\"{_savedPath}\"");
    }

    private void CopyImage(BitmapSource? image)
    {
        if (image is null) { _status.Text = "The capture is not available."; return; }
        _status.Text = ClipboardWriter.SetImage(image) switch
        {
            ImageClipboardResult.ImageAndJpeg => "Copied to clipboard.",
            ImageClipboardResult.ImageOnly => "Image copied. JPEG file paste is unavailable.",
            _ => "Could not copy to the clipboard. Try again.",
        };
    }

    private void Save()
    {
        try
        {
            _savedPath = Exporter.Save(Current(), _prefs);
            _status.Text = "Saved " + _savedPath;
            _openFolder.Visibility = _copyPath.Visibility = Visibility.Visible;
            _notify("Saved", _savedPath, _savedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Save failed", ex);
            _status.Text = "Save failed: " + ex.Message;
        }
    }

    // ---- window geometry (physical px, validated against monitors) -----------------------------

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (_prefs.EditorBounds is { Length: 4 } b)
        {
            var saved = new RectPx(b[0], b[1], b[2], b[3]);
            bool visible = MonitorEnumerator.Current.Any(m => m.Bounds.Intersect(saved).Width >= 100 && m.Bounds.Intersect(saved).Height >= 50);
            if (visible && saved.Width >= 300 && saved.Height >= 200)
                NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, saved.X, saved.Y, saved.Width, saved.Height, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
        if (_prefs.EditorMaximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        _prefs.EditorMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal && NativeMethods.GetWindowRect(hwnd, out var r))
            _prefs.EditorBounds = new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top };
        try { _persist(); } catch (Exception ex) { Log.Warn("Could not persist viewer geometry: " + ex.Message); }
    }
}
