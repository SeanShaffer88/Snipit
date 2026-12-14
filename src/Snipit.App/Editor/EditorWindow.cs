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
internal sealed partial class EditorWindow : Window
{
    private enum EditTool { None, Arrow, Line, Rect, Ellipse, Pen, Highlight, Text, Callout, Step, Crop, Blur, Pixelate, Redact, Fill }

    private static readonly (string Name, string Hex)[] Palette =
    {
        ("Red", "#E5484D"), ("Orange", "#F76B15"), ("Yellow", "#F2CC39"), ("Green", "#46A758"),
        ("Blue", "#2D9CFF"), ("White", "#FFFFFF"), ("Black", "#111111"),
    };

    private readonly Preferences _prefs;

    // Settings may replace its copy while this editor remains open.
    private readonly Func<Preferences> _currentPrefs;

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

    private Button _undoBtn = new(), _redoBtn = new(), _deleteBtn = new(), _fitBtn = new(), _actualBtn = new();

    private TextBlock? _zoomLabel;

    private readonly ComboBox _widthBox = new() { Width = 54, Height = 24, ToolTip = "Stroke width — also sets text size and privacy strength.", Tag = EditorChrome.Keep };

    private readonly EditSession _session;

    private EditTool _tool = EditTool.None;

    private string _color = Palette[0].Hex;

    private double _width = 4;

    private EditShape? _live;
    private readonly List<double> _penPoints = new();
    private const int MaxPenPoints = 4096;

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

    public EditorWindow(CaptureResult cap, CaptureMeta meta, int monitorCount, int delay, Func<Preferences> currentPrefs, Action persist,
        Action<string, string, string?> notify, EditorDocument.Contents? project = null, string? projectPath = null)
    {
        _currentPrefs = currentPrefs; _prefs = currentPrefs(); _persist = persist; _notify = notify;
        Title = "Snipit";
        Width = 1180; Height = 720; MinWidth = 920; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        System.Windows.Automation.AutomationProperties.SetName(this, "Snipit viewer");

        _session = new EditSession(cap.Image, shapes: project?.Shapes, nextStep: project?.NextStep ?? 1);
        _projectPath = projectPath;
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
        _annotation.Focusable = true;
        KeyboardNavigation.SetIsTabStop(_annotation, false);
        System.Windows.Automation.AutomationProperties.SetName(_annotation, "Capture canvas");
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
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SaveAs, (_, _) => _ = SaveProjectAsync()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => _ = CopyImageAsync()));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(ApplicationCommands.SaveAs, Key.S, ModifierKeys.Control | ModifierKeys.Shift));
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
        // The glyph chips read as "minus" and "plus" to a screen reader; name them for what they do.
        System.Windows.Automation.AutomationProperties.SetName(zoomOut, "Zoom out");
        System.Windows.Automation.AutomationProperties.SetName(zoomIn, "Zoom in");
        System.Windows.Automation.AutomationProperties.SetName(_actualBtn, "100% (actual size)");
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
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Background = _chrome.Surface, VerticalAlignment = VerticalAlignment.Center };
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
        Tool("Pen", EditTool.Pen, "Pen: drag to draw a freehand stroke.");
        Tool("Highlight", EditTool.Highlight, "Highlight: drag a translucent box over part of the image.");
        Tool("Text", EditTool.Text, "Text: click, type, press Enter. Emojis work too.");
        bar.Children.Add(BuildWatermarkButton());
        Tool("Callout", EditTool.Callout, "Callout: drag from the point of interest to the label, type, and press Enter.");
        Tool("Step 1", EditTool.Step, "Numbered step: click to place the next number.");
        Tool("Crop", EditTool.Crop, "Keep only the area you select. Existing annotations become part of the image. Undo restores the full image.");
        Tool("Fill", EditTool.Fill, "Fill matching base pixels with the selected color. Click, or use the arrow keys and press Enter. Esc exits.");
        bar.Children.Add(BuildCutStripButton());
        Tool("Blur", EditTool.Blur, "Privacy: drag a rectangle to blur it.");
        Tool("Mosaic", EditTool.Pixelate, "Privacy: drag a rectangle to pixelate it.");
        Tool("Redact", EditTool.Redact, "Draw a black box over sensitive information. Existing annotations become part of the image. Undo restores your edits.");

        foreach (var (name, hex) in Palette)
        {
            var swatch = _chrome.ColorSwatch(name, hex, hex == _color);
            swatch.Checked += (_, _) => SetColor(hex);
            // Clicking the current swatch still applies it to an annotation made in a different colour.
            swatch.Click += (_, _) => SetColor(hex);
            _annotationColorSwatches.Add((hex, swatch));
            bar.Children.Add(swatch);
        }
        bar.Children.Add(CreateCustomColorButton());

        System.Windows.Automation.AutomationProperties.SetName(_widthBox, "Stroke width");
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
        bar.Children.Add(BuildAdjustMenu());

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
        var panel = new DockPanel();
        var saveProject = ZoomChip("Save editable project…", "Save an editable copy with your annotations. Key: Ctrl+Shift+S.", 154);
        System.Windows.Automation.AutomationProperties.SetName(saveProject, "Save editable project");
        System.Windows.Automation.AutomationProperties.SetHelpText(saveProject, (string)saveProject.ToolTip);
        saveProject.Margin = new Thickness(6);
        saveProject.HorizontalAlignment = HorizontalAlignment.Left;
        saveProject.Click += (_, _) => _ = SaveProjectAsync();
        panel.Children.Add(saveProject);
        DockPanel.SetDock(saveProject, Dock.Top);
        panel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = tb });
        return new Border { Width = 260, Background = _chrome.Surface, BorderBrush = _chrome.Edge, BorderThickness = new Thickness(1, 0, 0, 0), Child = panel };
    }

}
