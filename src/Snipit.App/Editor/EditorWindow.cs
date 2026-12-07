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
/// text, numbered steps, callouts) and privacy tools (blur, mosaic). Annotations are
/// separate objects — select one to move, resize or delete it — and only Save, Copy or Pin
/// flattens them into pixels, at native resolution, on a worker thread.
/// </summary>
/// <remarks>
/// The canvas is a scrollable stage (image + annotation layer) scaled by
/// <see cref="CanvasViewport"/>: wheel zooms around the pointer, Ctrl+wheel zooms too,
/// middle-drag or Space+drag pans, scroll bars cover captures larger than the window. Windows
/// are per-monitor DPI aware, so the capture is laid out at image pixels ÷ the window's DPI
/// scale and the canvas is rendered with high-quality scaling.
/// </remarks>
internal sealed class EditorWindow : Window
{
    private enum EditTool { None, Arrow, Line, Rect, Ellipse, Text, Step, Blur, Pixelate }

    private static readonly string[] Palette = { "#E5484D", "#F76B15", "#F2CC39", "#46A758", "#2D9CFF", "#FFFFFF", "#111111" };

    private readonly Preferences _prefs;
    private readonly Action _persist;
    private readonly Action<string, string, string?> _notify;
    private readonly Image _image = new();
    private readonly AnnotationCanvas _annotation = new();
    private readonly Grid _stage = new();
    private readonly ScrollViewer _scroll;
    private readonly CanvasViewport _viewport;
    private bool _refitOnResize;
    private bool _sized;
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4, 8, 4), Tag = EditorChrome.Keep };
    private readonly Button _openFolder = new() { Content = "Open folder", Visibility = Visibility.Collapsed, Margin = new Thickness(4, 0, 4, 0), ToolTip = "Show the saved file in Explorer." };
    private readonly Button _copyPath = new() { Content = "Copy path", Visibility = Visibility.Collapsed, Margin = new Thickness(4, 0, 4, 0), ToolTip = "Copy the saved file's full path to the clipboard." };
    private readonly EditorChrome _chrome = new(SystemParameters.HighContrast);
    private readonly Dictionary<EditTool, Button> _toolButtons = new();
    private readonly List<Border> _swatches = new();
    private Button _undoBtn = new(), _redoBtn = new(), _deleteBtn = new(), _fitBtn = new(), _actualBtn = new();
    private TextBlock? _zoomLabel;
    private readonly ComboBox _widthBox = new() { Width = 54, Height = 24, ToolTip = "Stroke width — also sets text size and privacy strength.", Tag = EditorChrome.Keep };

    private readonly EditSession _session;
    private EditTool _tool = EditTool.None;
    private string _color = Palette[0];
    private double _width = 4;
    private EditShape? _live;
    private TextBox? _textBox;
    private EditShape? _pendingCallout;
    private int _editingIndex = -1;
    private Point _textBoxAnchor;
    private string? _savedPath;

    // ---- object editing -------------------------------------------------------------------------
    private int _selected = -1;
    private HandleGrip _grip = HandleGrip.None;
    private EditShape? _dragStart;
    private Point _dragOrigin;          // press position, image pixels
    private bool _dragChanged;
    private bool _panning;
    private Point _panOrigin;           // press position, device-independent
    private bool _busyFlattening;

    public EditorWindow(CaptureResult cap, CaptureMeta meta, int monitorCount, int delay, Preferences prefs, Action persist, Action<string, string, string?> notify)
    {
        _prefs = prefs; _persist = persist; _notify = notify;
        Title = "Snipit";
        Width = 1180; Height = 720; MinWidth = 920; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        System.Windows.Automation.AutomationProperties.SetName(this, "Snipit viewer");

        _session = new EditSession(cap.Image);
        _session.Changed += RefreshFromSession;
        _session.ShapesChanged += RefreshShapes;

        _stage.Children.Add(_image);
        _stage.Children.Add(_annotation);
        _stage.ClipToBounds = true;
        _stage.Background = Brushes.Transparent;
        _image.Stretch = Stretch.Fill;
        _image.HorizontalAlignment = HorizontalAlignment.Left;
        _image.VerticalAlignment = VerticalAlignment.Top;
        _annotation.HorizontalAlignment = HorizontalAlignment.Left;
        _annotation.VerticalAlignment = VerticalAlignment.Top;
        _scroll = new ScrollViewer
        {
            Content = _stage,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
            CanContentScroll = false,
            PanningMode = PanningMode.None,        // panning is ours: middle-drag and Space+drag
            Focusable = false,
            Tag = EditorChrome.Keep,
        };
        _viewport = new CanvasViewport(_scroll, _stage);
        _viewport.ZoomChanged += OnZoomChanged;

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
        root.Children.Add(new Border { Background = _chrome.CanvasBg, Child = _scroll });
        root.Background = _chrome.CanvasBg;
        Content = root;
        if (!SystemParameters.HighContrast) Loaded += (_, _) => TesselTheme.Apply(this);
        else { Background = _chrome.CanvasBg; Foreground = _chrome.Ink; }
        Loaded += (_, _) =>
        {
            // The fit-the-window zoom needs a measured viewport, so the stage is sized here and
            // a window resize re-fits while the user has not zoomed by hand.
            var dpi = VisualTreeHelper.GetDpi(this);
            _viewport.SetDisplayScale(dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1);
            SizeStageForCapture();
            _viewport.Fit();
            _refitOnResize = true;
            if (_session.Shapes.Count > 0)
                _status.Text = $"{_session.Shapes.Count} annotation(s) here — click one to select it, drag to move, "
                               + "handles to resize, Delete to remove, or double-click text to change it.";
        };

        _image.Source = _session.BaseBitmap;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);   // smooth at every zoom
        RenderOptions.SetEdgeMode(_annotation, EdgeMode.Unspecified);
        _annotation.SetShapes(_session.Shapes);

        _openFolder.Click += (_, _) => { if (_savedPath is not null) Process.Start("explorer.exe", $"/select,\"{_savedPath}\""); };
        _copyPath.Click += async (_, _) =>
        {
            if (_savedPath is null) return;
            string path = _savedPath;
            bool ok = await Task.Run(() => ClipboardWriter.SetText(path));
            _status.Text = ok ? "Path copied." : "Clipboard busy.";
        };

        _annotation.MouseLeftButtonDown += OnCanvasDown;
        _annotation.MouseMove += OnCanvasMove;
        _annotation.MouseLeftButtonUp += OnCanvasUp;
        _annotation.MouseRightButtonDown += (_, e) => { CancelText(); CancelLive(); Select(-1); e.Handled = true; };
        // Ctrl+wheel zooms around the pointer; a plain wheel keeps scrolling the capture, which
        // is what a screenshot taller than the window needs. The wheel bubbles to the
        // ScrollViewer when it is not handled here.
        _scroll.PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            _viewport.Wheel(e.Delta, e.GetPosition(_scroll));
            e.Handled = true;
        };
        _annotation.MouseDown += OnCanvasMiddleDown;
        _annotation.MouseUp += OnCanvasMiddleUp;
        _scroll.SizeChanged += (_, _) => { if (_refitOnResize) _viewport.Fit(); };

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => Save()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => _ = CopyImageAsync()));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Copy, Key.C, ModifierKeys.Control));
        PreviewKeyDown += OnPreviewKey;

        RefreshFromSession();
        _status.Text = meta.Mode + (cap.HasGaps ? " · monitor layout has gaps (matte fill)" : "")
            + " — Ctrl+wheel zooms, middle-drag pans; pick a tool to annotate, or click an annotation to move it.";
    }

    // ---- UI construction -----------------------------------------------------------------------

    private UIElement BuildToolbar()
    {
        var postActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Button Add(string label, string icon, string tip, Action a)
        {
            var b = _chrome.ActionCell(label, icon, tip); b.Click += (_, _) => a(); postActions.Children.Add(b);
            return b;
        }
        Add("Copy", "copy", "Copy the capture with its annotations to the clipboard. Key: Ctrl+C.", () => _ = CopyImageAsync());
        _undoBtn = Add("Undo", "undo", "Undo the last edit. Key: Ctrl+Z.", () => _session.Undo());
        _redoBtn = Add("Redo", "redo", "Redo an undone edit. Key: Ctrl+Y.", () => _session.Redo());
        Add("Pin", "pin", "Pin this capture to the screen, always on top, like a sticky note.", PinCurrent);
        if (!string.IsNullOrWhiteSpace(_prefs.ExternalEditorPath))
            Add("Open in editor", "external", "Save, then open the capture in the external editor set in Settings.", () => OpenExternal());
        Add("Reveal", "folder", "Save if needed, then show the capture in Explorer.", () => Reveal());

        var zoom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _fitBtn = ZoomChip("Fit", "Fit the whole capture in the window. Key: Ctrl+0.");
        _actualBtn = ZoomChip("100%", "Show the capture at its real size. Key: Ctrl+1.");
        var zoomOut = ZoomChip("−", "Zoom out. Key: Ctrl+minus.", 30);
        var zoomIn = ZoomChip("+", "Zoom in. Key: Ctrl+plus.", 30);
        _fitBtn.Click += (_, _) => _viewport.Fit();
        _actualBtn.Click += (_, _) => _viewport.ActualSize();
        zoomOut.Click += (_, _) => _viewport.ZoomStep(-1);
        zoomIn.Click += (_, _) => _viewport.ZoomStep(1);
        _zoomLabel = new TextBlock { Text = "100%", MinWidth = 40, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = _chrome.Muted, Tag = EditorChrome.Keep };
        zoom.Children.Add(zoomOut); zoom.Children.Add(_fitBtn); zoom.Children.Add(_zoomLabel); zoom.Children.Add(_actualBtn); zoom.Children.Add(zoomIn);
        postActions.Children.Add(zoom);

        var save = _chrome.SaveButton("Save to the output folder, annotations flattened in."); save.Click += (_, _) => Save(); postActions.Children.Add(save);
        var bar = new Border { Background = _chrome.Bar, BorderBrush = _chrome.Edge, BorderThickness = new Thickness(0, 0, 0, 1), Child = postActions };
        return bar;
    }

    private Button ZoomChip(string label, string tip, double width = 46)
    {
        var b = new Button
        {
            Content = label, Height = 24, MinWidth = width, Margin = new Thickness(2, 0, 2, 0), FontSize = 11,
            ToolTip = tip, Tag = EditorChrome.Keep, Foreground = _chrome.Ink, Template = _chrome.ChipTemplate,
        };
        return b;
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
        Tool("Arrow", EditTool.Arrow, "Arrow: drag from tail to head. Click an existing arrow to adjust it.");
        Tool("Line", EditTool.Line, "Line: drag.");
        Tool("Box", EditTool.Rect, "Rectangle outline: drag.");
        Tool("Oval", EditTool.Ellipse, "Ellipse outline: drag.");
        Tool("Text", EditTool.Text, "Text: click, type, press Enter. Emojis work too.");
        Tool("Step 1", EditTool.Step, "Numbered step: click to place the next number.");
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
        _widthBox.SelectionChanged += (_, _) => { if (_widthBox.SelectedItem is double d) { _width = d; ApplyStyleToSelection(); } };
        bar.Children.Add(_widthBox);

        _deleteBtn = new Button
        {
            Content = "Delete", Height = 24, MinWidth = 52, Margin = new Thickness(12, 3, 2, 3), FontSize = 11, IsEnabled = false,
            ToolTip = "Delete the selected annotation. Key: Delete.", Tag = EditorChrome.Keep, Foreground = _chrome.Ink, Template = _chrome.ChipTemplate,
        };
        _deleteBtn.Click += (_, _) => DeleteSelected();
        bar.Children.Add(_deleteBtn);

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
        _annotation.Cursor = tool == EditTool.None ? Cursors.Arrow : Cursors.Cross;
        if (tool != EditTool.None) { Select(-1); _status.Text = ToolStatus(tool); }
        else if (_selected >= 0) _status.Text = SelectionStatus();
    }

    private static string ToolStatus(EditTool tool) => tool switch
    {
        EditTool.Arrow => "Arrow: drag from tail to head.",
        EditTool.Line => "Line: drag.",
        EditTool.Rect => "Rectangle: drag.",
        EditTool.Ellipse => "Ellipse: drag.",
        EditTool.Text => "Text: click, type, press Enter (Esc cancels).",
        EditTool.Step => "Numbered step: click to place the next number.",
        EditTool.Blur => "Blur: drag a rectangle.",
        EditTool.Pixelate => "Mosaic: drag a rectangle.",
        _ => "Pointer: click an annotation to select it, then drag to move or use a handle to resize.",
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
        // Choosing a colour with an annotation selected restyles it, which is what the click means.
        if (_selected >= 0 && _selected < _session.Shapes.Count)
        {
            var shape = _session.Shapes[_selected];
            _session.Replace(_selected, shape with { Color = hex });
            _status.Text = "Colour applied to the selected annotation.";
        }
    }

    private void ApplyStyleToSelection()
    {
        if (_selected < 0 || _selected >= _session.Shapes.Count) return;
        var shape = _session.Shapes[_selected];
        if (Math.Abs(shape.Width - _width) < 0.001) return;
        _session.Replace(_selected, shape with { Width = _width });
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
        var img = e.GetPosition(_annotation);   // the layer's space is image pixels
        _dragOrigin = img;
        _dragChanged = false;

        // A tool draws new shapes; with no tool, the canvas is an object editor.
        if (_tool != EditTool.None)
        {
            Select(-1);
            if (_tool == EditTool.Step)
            {
                _session.Add(new EditShape(EditShapeKind.Step, img.X, img.Y, img.X, img.Y, _color, _width, Number: _session.NextStep));
                return;
            }
            if (_tool == EditTool.Text) { OpenTextEditor(_viewport.ToStage(img.X, img.Y), null); return; }
            _live = _tool is EditTool.Blur or EditTool.Pixelate
                ? new EditShape(EditShapeKind.Rectangle, img.X, img.Y, img.X, img.Y, _color, 1)
                : new EditShape(KindOf(_tool), img.X, img.Y, img.X, img.Y, _color, _width);
            _annotation.CaptureMouse();
            _annotation.SetLive(_live);
            return;
        }

        // Pointer: pick up a shape (the one already selected wins, so its grips stay usable).
        // Tolerances are given in image pixels, so they hold their on-screen size at every zoom.
        double gripPixels = Math.Max(ShapeTransform.GripTolerance, _annotation.GripSize);
        if (_selected >= 0 && _selected < _session.Shapes.Count)
        {
            var grip = ShapeTransform.GripAt(_session.Shapes[_selected], img.X, img.Y, gripPixels);
            if (grip != HandleGrip.None)
            {
                _grip = grip;
                _dragStart = _session.Shapes[_selected];
                _session.BeginGesture();
                _annotation.CaptureMouse();
                return;
            }
        }
        int hit = ShapeTransform.HitTest(_session.Shapes, img.X, img.Y, Math.Max(3, gripPixels / 2));
        if (hit < 0) { Select(-1); return; }
        if (e.ClickCount == 2 && _session.Shapes[hit].Kind is EditShapeKind.Text or EditShapeKind.Callout)
        {
            Select(hit);
            EditTextOf(hit);
            return;
        }
        Select(hit);
        _grip = HandleGrip.Body;
        _dragStart = _session.Shapes[hit];
        _session.BeginGesture();
        _annotation.CaptureMouse();
    }

    private void OnCanvasMove(object sender, MouseEventArgs e)
    {
        if (_panning)
        {
            var now = e.GetPosition(this);
            _viewport.Pan(now.X - _panOrigin.X, now.Y - _panOrigin.Y);
            _panOrigin = now;
            return;
        }
        var img = e.GetPosition(_annotation);
        if (_live is not null && _tool != EditTool.None)
        {
            _live = _live with { X2 = img.X, Y2 = img.Y };
            _annotation.SetLive(_live);
            return;
        }
        if (_dragStart is null || _selected < 0) { UpdateCursor(img); return; }
        var at = img;
        double dx = at.X - _dragOrigin.X, dy = at.Y - _dragOrigin.Y;
        if (!_dragChanged && Math.Abs(dx) < 1 && Math.Abs(dy) < 1) return;   // ignore sub-pixel jitter
        _dragChanged = true;
        var bounds = new RectPx(0, 0, _viewport.ImageWidth, _viewport.ImageHeight);
        var moved = _grip == HandleGrip.Body
            ? ShapeTransform.Move(_dragStart, dx, dy)
            : ShapeTransform.Resize(_dragStart, _grip, at.X, at.Y, bounds);
        _session.LiveReplace(_selected, moved);
    }

    private void OnCanvasUp(object sender, MouseButtonEventArgs e)
    {
        if (_panning) { EndPan(); return; }
        if (_annotation.IsMouseCaptured) _annotation.ReleaseMouseCapture();
        if (_live is not null && _tool != EditTool.None)
        {
            var at = e.GetPosition(_annotation);
            var live = _live with { X2 = at.X, Y2 = at.Y };
            CancelLive();
            var bounds = live.Bounds();
            if (_tool is EditTool.Blur or EditTool.Pixelate)
            {
                if (bounds.Width >= 4 && bounds.Height >= 4)
                {
                    // The pixel tools bake into the base image; they are not annotations.
                    if (_tool == EditTool.Blur) _session.ApplyBlur(bounds, Math.Max(2, (int)_width * 3));
                    else _session.ApplyPixelate(bounds, Math.Max(4, (int)_width * 4));
                    _status.Text = _tool == EditTool.Blur ? "Region blurred." : "Region pixelated.";
                }
                return;
            }
            if (bounds.Width < 2 && bounds.Height < 2) return;
            _session.Add(live);
            Select(_session.Shapes.Count - 1);
            return;
        }
        if (_dragStart is null) return;
        _dragStart = null;
        _grip = HandleGrip.None;
        if (!_dragChanged) { _session.CommitGesture(false); _status.Text = SelectionStatus(); return; }
        _session.CommitGesture(true);
        _status.Text = SelectionStatus();
    }

    private void OnCanvasMiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        _panOrigin = e.GetPosition(this);
        _panning = true;
        _annotation.CaptureMouse();
        _annotation.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private void OnCanvasMiddleUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !_panning) return;
        EndPan();
        e.Handled = true;
    }

    private void EndPan()
    {
        _panning = false;
        if (_annotation.IsMouseCaptured) _annotation.ReleaseMouseCapture();
        _annotation.Cursor = _tool == EditTool.None ? Cursors.Arrow : Cursors.Cross;
    }

    private void UpdateCursor(Point onCanvas)
    {
        if (_tool != EditTool.None) return;
        var img = onCanvas;   // the layer's own coordinates are image pixels
        // Grips are drawn at a constant on-screen size, so a hover must use that same size in
        // image pixels — at 400% a grip is a quarter of the image pixels it is at 100%.
        double gripPixels = Math.Max(ShapeTransform.GripTolerance, _annotation.GripSize);
        HandleGrip grip = _selected >= 0 && _selected < _session.Shapes.Count
            ? ShapeTransform.GripAt(_session.Shapes[_selected], img.X, img.Y, gripPixels)
            : HandleGrip.None;
        _annotation.Cursor = grip switch
        {
            HandleGrip.Body => Cursors.SizeAll,
            HandleGrip.Start or HandleGrip.End => Cursors.Cross,
            HandleGrip.TopLeft or HandleGrip.BottomRight => Cursors.SizeNWSE,
            HandleGrip.TopRight or HandleGrip.BottomLeft => Cursors.SizeNESW,
            HandleGrip.Top or HandleGrip.Bottom => Cursors.SizeNS,
            HandleGrip.Left or HandleGrip.Right => Cursors.SizeWE,
            _ => ShapeTransform.HitTest(_session.Shapes, img.X, img.Y, 4) >= 0 ? Cursors.Hand : Cursors.Arrow,
        };
    }

    private static EditShapeKind KindOf(EditTool tool) => tool switch
    {
        EditTool.Arrow => EditShapeKind.Arrow,
        EditTool.Line => EditShapeKind.Line,
        EditTool.Rect => EditShapeKind.Rectangle,
        EditTool.Ellipse => EditShapeKind.Ellipse,
        _ => EditShapeKind.Line,
    };

    private void CancelLive()
    {
        if (_annotation.IsMouseCaptured && !_panning) _annotation.ReleaseMouseCapture();
        _live = null;
        _annotation.SetLive(null);
    }

    // ---- selection ------------------------------------------------------------------------------

    private void Select(int index)
    {
        _selected = index;
        _annotation.SetSelected(index);
        _deleteBtn.IsEnabled = index >= 0;
        if (index >= 0 && index < _session.Shapes.Count) _status.Text = SelectionStatus();
    }

    private string SelectionStatus()
    {
        if (_selected < 0 || _selected >= _session.Shapes.Count) return ToolStatus(_tool);
        var s = _session.Shapes[_selected];
        string kind = ShapeTransform.IsSegment(s) ? "line" : s.Kind.ToString().ToLowerInvariant();
        return $"Selected {kind} — drag to move, drag a handle to resize, Delete removes it.";
    }

    private void DeleteSelected()
    {
        if (_selected < 0) return;
        if (_session.Delete(_selected))
        {
            _status.Text = "Annotation deleted. Ctrl+Z restores it.";
            Select(-1);
        }
    }

    private void SelectNext(int direction)
    {
        int count = _session.Shapes.Count;
        if (count == 0) return;
        int next = _selected < 0 ? (direction > 0 ? 0 : count - 1) : (_selected + direction + count) % count;
        Select(next);
    }

    private void Nudge(double dx, double dy)
    {
        if (_selected < 0 || _selected >= _session.Shapes.Count) return;
        var shape = ShapeTransform.Move(_session.Shapes[_selected], dx, dy);
        _session.Replace(_selected, shape);
    }

    // ---- text -----------------------------------------------------------------------------------

    /// <summary>Opens the in-place text box at a stage point (a new label or callout).</summary>
    private void OpenTextEditor(Point at, EditShape? callout)
    {
        if (_textBox is not null) CommitText();
        var box = TextBoxAt(at, callout is null ? "" : "Note",
            "Type the annotation, then press Enter. Emojis work too.");
        _pendingCallout = callout;
        _editingIndex = -1;
        _textBoxAnchor = at;
        ShowTextBox(box);
        _status.Text = "Type the text, press Enter to place it (Esc cancels).";
    }

    /// <summary>Re-opens the text of an existing label, so a typo is a double-click and an Enter.</summary>
    private void EditTextOf(int index)
    {
        if (index < 0 || index >= _session.Shapes.Count) return;
        var shape = _session.Shapes[index];
        CancelText();
        var box = TextBoxAt(StagePointOf(shape), shape.Text ?? "",
            "Change the text, then press Enter. Esc keeps the old text.");
        _editingIndex = index;
        _pendingCallout = null;
        _textBoxAnchor = StagePointOf(shape);
        ShowTextBox(box);
        box.SelectAll();
        _status.Text = "Editing the text — Enter keeps the change, Esc leaves it as it was.";
    }

    /// <summary>An image-pixel point as a position on the stage (which is laid out, then scaled by the zoom).</summary>
    private Point StagePointOf(EditShape shape) => StagePointOf(shape.X1, shape.Y1);

    private Point StagePointOf(double imageX, double imageY) => _viewport.ToStage(imageX, imageY);

    /// <summary>
    /// The in-place text box lives on the stage, which is scaled by the zoom, so its font and
    /// minimum width are divided by the zoom to keep them a constant size on screen.
    /// </summary>
    private TextBox TextBoxAt(Point at, string text, string tip) => new()
    {
        Text = text, MinWidth = 140 / Math.Max(0.05, _viewport.Zoom),
        FontSize = 14 / Math.Max(0.05, _viewport.Zoom),
        Foreground = Brushes.Black, Background = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(at.X, at.Y, 0, 0), Tag = EditorChrome.Keep, ToolTip = tip,
    };

    private void ShowTextBox(TextBox box)
    {
        _textBox = box;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { CommitText(); e.Handled = true; }
            else if (e.Key == Key.Escape) { CancelText(); e.Handled = true; }
        };
        box.LostFocus += (_, _) => CommitText();
        _stage.Children.Add(box);
        box.Focus();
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
        int editing = _editingIndex;
        _editingIndex = -1;
        _stage.Children.Remove(box);
        if (editing >= 0 && editing < _session.Shapes.Count)
        {
            // Re-editing an existing label: blank text deletes it, anything else replaces it.
            if (string.IsNullOrWhiteSpace(text)) _session.Delete(editing);
            else _session.Replace(editing, _session.Shapes[editing] with { Text = text });
            Select(string.IsNullOrWhiteSpace(text) ? -1 : editing);
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;
        // The box's margin is a stage point (device-independent, already zoomed), so convert it
        // back to image pixels before it becomes an annotation.
        var at = new Point(anchor.X * _viewport.DisplayScale, anchor.Y * _viewport.DisplayScale);
        if (callout is not null) _session.Add(callout with { Text = text });
        else _session.Add(new EditShape(EditShapeKind.Text, at.X, at.Y, at.X, at.Y, _color, _width, Text: text));
        Select(_session.Shapes.Count - 1);
    }

    private void CancelText()
    {
        var box = _textBox;
        if (box is null) return;
        _textBox = null;
        _pendingCallout = null;
        _editingIndex = -1;
        _stage.Children.Remove(box);
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        if (_textBox is not null) return;   // the text box owns its keys
        switch (e.Key)
        {
            case Key.Escape:
                if (_live is not null) { CancelLive(); e.Handled = true; return; }
                if (_tool != EditTool.None) { SetTool(EditTool.None); e.Handled = true; return; }
                if (_selected >= 0) { Select(-1); e.Handled = true; return; }
                Close();
                e.Handled = true;
                return;
            case Key.Z when ctrl:
                if (shift) _session.Redo(); else _session.Undo();
                Select(Math.Min(_selected, _session.Shapes.Count - 1));
                e.Handled = true;
                return;
            case Key.Y when ctrl:
                _session.Redo();
                e.Handled = true;
                return;
            case Key.Delete or Key.Back when _selected >= 0:
                DeleteSelected();
                e.Handled = true;
                return;
            case Key.Tab:
                SelectNext(shift ? -1 : 1);
                e.Handled = true;
                return;
            case Key.Left or Key.Right or Key.Up or Key.Down when _selected >= 0:
            {
                double step = shift ? 10 : 1;
                if (e.Key == Key.Left) Nudge(-step, 0);
                else if (e.Key == Key.Right) Nudge(step, 0);
                else if (e.Key == Key.Up) Nudge(0, -step);
                else Nudge(0, step);
                e.Handled = true;
                return;
            }
            case Key.D0 or Key.NumPad0 when ctrl:
                _viewport.Fit();
                e.Handled = true;
                return;
            case Key.D1 or Key.NumPad1 when ctrl:
                _viewport.ActualSize();
                e.Handled = true;
                return;
            case Key.OemPlus or Key.Add when ctrl:
                _viewport.ZoomStep(1);
                e.Handled = true;
                return;
            case Key.OemMinus or Key.Subtract when ctrl:
                _viewport.ZoomStep(-1);
                e.Handled = true;
                return;
        }
    }

    private void OnZoomChanged()
    {
        // Grips and hit tolerances are sized in image pixels; keep them a constant on-screen size.
        // The field is checked because the viewport can raise this while the window is built.
        if (_annotation is not null) _annotation.GripSize = GripPixels();
        UpdateZoomLabel();
    }

    private void UpdateZoomLabel()
    {
        if (_fitBtn is null || _zoomLabel is null) return;
        int percent = (int)Math.Round(_viewport.Zoom * 100);
        _zoomLabel.Text = percent + "%";
        _fitBtn.FontWeight = _viewport.IsFit ? FontWeights.Bold : FontWeights.Normal;
        _actualBtn.FontWeight = Math.Abs(percent - 100) < 1 ? FontWeights.Bold : FontWeights.Normal;
    }

    // ---- session wiring -------------------------------------------------------------------------

    private void RefreshFromSession()
    {
        _image.Source = _session.BaseBitmap;
        SizeStageForCapture();
        RefreshShapes();
        _undoBtn.IsEnabled = _session.CanUndo;
        _redoBtn.IsEnabled = _session.CanRedo;
    }

    private void RefreshShapes()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double scale = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        bool changed = Math.Abs(scale - _viewport.DisplayScale) > 0.0001;
        _viewport.SetDisplayScale(scale);
        if (changed) { _viewport.SetImage(_session.Width, _session.Height, _session.BaseBitmap.DpiX); ApplyAnnotationScale(); }
        _annotation.SetShapes(_session.Shapes);
        _annotation.SetSelected(_selected >= 0 && _selected < _session.Shapes.Count ? _selected : -1);
        UpdateZoomLabel();
    }

    /// <summary>The capture is sized once, when the window first has a layout to fit it into.</summary>
    private void SizeStageForCapture()
    {
        if (_sized) return;
        // The scale must be known before the stage is sized: the window's DPI is available from
        // the first layout pass, and Loaded sets it again for the per-monitor case.
        var dpi = VisualTreeHelper.GetDpi(this);
        if (dpi.DpiScaleX > 0) _viewport.SetDisplayScale(dpi.DpiScaleX);
        _sized = true;
        _viewport.SetImage(_session.Width, _session.Height, _session.BaseBitmap.DpiX);
        ApplyAnnotationScale();
        _annotation.GripSize = GripPixels();
    }

    /// <summary>
    /// The annotation layer covers the whole capture at image-pixel coordinates; it is laid out
    /// at full size and scaled down by the display factor so it lands exactly on the image.
    /// </summary>
    private void ApplyAnnotationScale()
    {
        double scale = Math.Max(0.0001, _viewport.DisplayScale);
        _annotation.Width = _session.Width;
        _annotation.Height = _session.Height;
        _annotation.LayoutTransform = new ScaleTransform(1 / scale, 1 / scale);
    }

    /// <summary>
    /// A grip's size in image pixels that keeps it a constant size on screen at any zoom: the
    /// layer is shown at <c>image px × zoom</c> device-independent units, so 7 units across means
    /// 7 ÷ zoom image pixels.
    /// </summary>
    private double GripPixels() => Math.Max(1.5, 7 / Math.Max(0.05, _viewport.Zoom));

    // ---- actions ---------------------------------------------------------------------------------

    /// <summary>
    /// The image as it would be saved, composed on a worker thread: flattening a 4K capture with
    /// annotations takes long enough to be visible, and the window must keep responding (the
    /// session snapshots its frozen base and shapes, so editing during a save is safe).
    /// </summary>
    private async Task<BitmapSource?> ComposeAsync(string what)
    {
        if (_busyFlattening) { _status.Text = "Still composing the previous " + what + "…"; return null; }
        _busyFlattening = true;
        var (baseImage, shapes, width, height) = _session.Snapshot();
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            _status.Text = $"Composing the {what} at {width} × {height} px…";
            return await Task.Run(() => EditSession.Compose(baseImage, shapes, width, height));
        }
        catch (Exception ex)
        {
            Log.Error("Flattening the annotations failed", ex);
            _status.Text = "Could not compose the " + what + ": " + ex.Message;
            return null;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _busyFlattening = false;
        }
    }

    private void PinCurrent()
    {
        _ = PinAsync();
    }

    private async Task PinAsync()
    {
        if (await ComposeAsync("pin") is not { } image) return;
        try
        {
            new PinWindow(image, "Snipit — pinned").Show();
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
        if (_savedPath is null) { _ = SaveAsync(); return; }
        OpenInExternalEditor(_savedPath);
    }

    private void OpenInExternalEditor(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_prefs.ExternalEditorPath.Trim()) { Arguments = WorkflowPlan.QuoteArg(path), UseShellExecute = true });
            _status.Text = "Opened in the external editor.";
        }
        catch (Exception ex) { Log.Error("External editor failed", ex); _status.Text = "Could not start the external editor: " + ex.Message; }
    }

    private void Reveal()
    {
        if (_savedPath is not null) { Process.Start("explorer.exe", $"/select,\"{_savedPath}\""); return; }
        _ = SaveAsync();
    }

    private async Task CopyImageAsync()
    {
        if (await ComposeAsync("copy") is not { } image) return;
        // The clipboard needs an STA thread with a message pump: stay on the UI thread.
        _status.Text = ClipboardWriter.SetImage(image) switch
        {
            ImageClipboardResult.ImageAndJpeg => "Copied to clipboard.",
            ImageClipboardResult.ImageOnly => "Image copied. JPEG file paste is unavailable.",
            _ => "Could not copy to the clipboard. Try again.",
        };
    }

    private void Save()
    {
        _ = SaveAsync();
    }

    private async Task SaveAsync()
    {
        if (await ComposeAsync("save") is not { } image) return;
        try
        {
            _savedPath = Exporter.Save(image, _prefs);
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

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // Per-monitor v2: moving the window to a display with another scale must re-fit, not
        // leave the capture at the previous display's zoom.
        // The stage is sized in device-independent units, so a new display scale changes its
        // size (and the annotation layer's scale) as well as the zoom that fits it.
        _viewport.SetDisplayScale(newDpi.DpiScaleX);
        _viewport.SetImage(_session.Width, _session.Height, _session.BaseBitmap.DpiX);
        ApplyAnnotationScale();
        _annotation.GripSize = GripPixels();
        RefreshShapes();
        _refitOnResize = true;
        UpdateZoomLabel();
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
