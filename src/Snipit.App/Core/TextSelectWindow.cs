using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>
/// The Text mode's answer surface: the text recognised inside the capture box, selectable
/// in place, styled like the capture toolbar (Carmine raised surface).
/// </summary>
/// <remarks>
/// Selecting text is the whole point of this window, so it is a real (read-only) text box
/// and every standard Windows text gesture works: drag of any length, double-click a word,
/// triple-click a line, shift+click, Ctrl+A. Two details make a small text area reliable
/// where the stock behaviour was not:
/// <list type="bullet">
/// <item>a press starts the selection at the caret immediately, so a drag shorter than the
/// framework's threshold still selects the characters it covers;</item>
/// <item>Ctrl+click adds or removes a whole recognised line — no drag precision needed at all.</item>
/// </list>
/// The selection is always visible: the highlight and the text drawn on it are set
/// explicitly (the theme's Carmine with white text), never left to the stock colours.
/// The whole recognised text is already on the clipboard when the window opens; Copy
/// selection (Ctrl+C) puts just the selected part back. Esc closes.
/// </remarks>
internal sealed class TextSelectWindow : Window
{
    /// <summary>Pointer travel, in device-independent pixels, that counts as a drag rather than a click.</summary>
    private const double DragSlop = 2;

    private readonly MonitorInfo _monitor;
    private readonly RectPx _rect;
    private readonly string _fullText;
    private readonly IReadOnlyList<TextRange> _lineSpans;
    private readonly TextReadResult _result;
    private readonly TextBox _box = new();
    private readonly TextBlock _status = new() { TextTrimming = TextTrimming.CharacterEllipsis, Tag = EditorChrome.Keep };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Tag = EditorChrome.Keep };
    private readonly Button _copy = new();
    private readonly Button _copyAll = new();
    private readonly List<TextRange> _extraLines = new();   // Ctrl+clicked lines, selected alongside the box's own selection

    private bool _dragging;
    private int _anchor;
    private Point _pressAt;

    public TextSelectWindow(TextReadResult result, RectPx rect, IReadOnlyList<MonitorInfo> monitors, bool autoCopied)
    {
        _result = result;
        _fullText = result.Text ?? "";
        _lineSpans = TextRead.LineSpans(result);
        _rect = rect;
        _monitor = VirtualDesktop.MonitorAt(monitors, rect.X + rect.Width / 2, rect.Y + rect.Height / 2)
                   ?? (monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0]);

        Title = "Snipit — captured text";
        Width = 470; Height = 430;
        MinWidth = 340; MinHeight = 200;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // A first guess at the on-screen spot; Place() pins it to physical pixels once shown.
        double s = _monitor.Scale;
        var b = _monitor.Bounds;
        Left = Math.Max(0, (rect.X - b.X) / s + b.X / s - Width / 2);
        Top = Math.Max(0, (rect.Y - b.Y) / s + b.Y / s - Height / 2);
        Topmost = true;
        ShowInTaskbar = false;
        AutomationProperties.SetName(this, "Snipit captured text");

        var heading = new TextBlock { Text = "Captured text", FontSize = 15, FontWeight = FontWeights.SemiBold };
        var headerRow = new DockPanel();
        DockPanel.SetDock(_count, Dock.Right);
        headerRow.Children.Add(_count);
        headerRow.Children.Add(heading);

        ConfigureBox();
        var footer = BuildFooter(autoCopied);

        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(headerRow, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(headerRow);
        root.Children.Add(footer);
        root.Children.Add(_box);
        Content = root;
        TesselTheme.Apply(this);
        StyleSelectionSurface();
        ShowCount();

        Loaded += (_, _) =>
        {
            Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
            SelectEverything();
        };
        PreviewKeyDown += OnPreviewKey;
    }

    /// <summary>The clipboard text for the current selection, or the whole text when nothing is selected.</summary>
    private string SelectionForClipboard() => TextRead.ForClipboard(_fullText, CurrentRanges());

    // ---- construction -------------------------------------------------------------------------

    private void ConfigureBox()
    {
        _box.Text = _fullText;
        _box.IsReadOnly = true;
        _box.IsReadOnlyCaretVisible = true;
        _box.AcceptsReturn = true;
        _box.AcceptsTab = true;
        _box.TextWrapping = TextWrapping.Wrap;
        _box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _box.VerticalContentAlignment = VerticalAlignment.Top;
        _box.HorizontalContentAlignment = HorizontalAlignment.Left;
        _box.Margin = new Thickness(0, 10, 0, 10);
        _box.MinHeight = 90;
        _box.FontSize = 14;
        _box.ToolTip = "Drag over the text to select any part of it. Double-click selects a word, triple-click a line, " +
                       "Ctrl+click adds a whole line, Ctrl+A selects everything, Ctrl+C copies the selection.";
        AutomationProperties.SetName(_box, "Recognised text");
        AutomationProperties.SetHelpText(_box,
            "Read-only. Select any part of the recognised text and press Ctrl+C, or use Copy selection. " +
            "Ctrl+click a line to add it to the selection without dragging.");

        _box.PreviewMouseLeftButtonDown += OnBoxPress;
        _box.PreviewMouseMove += OnBoxMove;
        _box.PreviewMouseLeftButtonUp += OnBoxRelease;
        _box.PreviewMouseWheel += (_, _) => { if (_extraLines.Count > 0) { _extraLines.Clear(); RefreshStatus(); } };
        _box.SelectionChanged += (_, _) => { if (_dragging) return; RefreshStatus(); };
        _box.PreviewKeyDown += (_, e) =>
        {
            // Any caret/selection command ends the Ctrl+clicked line additions so the two
            // notions of "selected" never disagree.
            if (_extraLines.Count == 0) return;
            bool caretMove = e.Key is Key.A or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Left or Key.Right or Key.Up or Key.Down;
            if (caretMove) { _extraLines.Clear(); RefreshStatus(); }
        };
    }

    private DockPanel BuildFooter(bool autoCopied)
    {
        _status.Text = TextRead.Explain(_result, autoCopied);
        _status.Foreground = TesselTheme.Muted;
        _status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_status, "Selection status");

        _copy.Content = "Copy selection";
        _copy.ToolTip = "Copy the text selected in the box, or everything when nothing is selected (Ctrl+C).";
        _copyAll.Content = "Copy all";
        _copyAll.ToolTip = "Copy the whole recognised text (Ctrl+Shift+C).";
        _copyAll.Margin = new Thickness(8, 0, 0, 0);
        var close = new Button { Content = "Close", IsCancel = true, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Close the panel (Esc)." };
        bool hasText = _fullText.Length > 0;
        _copy.IsEnabled = hasText;
        _copyAll.IsEnabled = hasText;
        _copy.Click += (_, _) => CopySelected(preferSelection: true);
        _copyAll.Click += (_, _) => CopySelected(preferSelection: false);
        close.Click += (_, _) => Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_copy);
        buttons.Children.Add(_copyAll);
        buttons.Children.Add(close);
        var footer = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(_status);
        return footer;
    }

    /// <summary>
    /// Sets the selection colours and caret for a dark surface, after the theme has run.
    /// The highlight is Carmine with white selected text, kept translucent: at full opacity
    /// the framework paints the highlight as an opaque overlay and the selected words are
    /// hidden under it. SelectionTextBrush carries the white, and it is honoured because
    /// the project file turns adorner selection rendering off.
    /// </summary>
    private void StyleSelectionSurface()
    {
        if (SystemParameters.HighContrast) return;   // the system's own highlight already has contrast
        _box.Background = TesselTheme.Surface;
        _box.Foreground = TesselTheme.Foreground;
        _box.BorderBrush = TesselTheme.Edge;
        _box.CaretBrush = TesselTheme.Foreground;
        _box.SelectionBrush = TesselTheme.Selection;
        _box.SelectionTextBrush = TesselTheme.SelectionText;
        _box.SelectionOpacity = 0.6;
    }

    // ---- selection ----------------------------------------------------------------------------

    /// <summary>Every selected range: the box's own selection plus any Ctrl+clicked lines, merged.</summary>
    private IReadOnlyList<TextRange> CurrentRanges()
    {
        var ranges = new List<TextRange>(_extraLines.Count + 1);
        if (!string.IsNullOrEmpty(_box.SelectedText)) ranges.Add(new TextRange(_box.SelectionStart, _box.SelectionLength));
        ranges.AddRange(_extraLines);
        return TextSelection.Merge(ranges);
    }

    /// <summary>
    /// Selects the whole text (the panel opens that way: the common case is "copy all of it").
    /// A mouse press then replaces that selection from the caret, so a drag narrows it normally.
    /// </summary>
    private void SelectEverything()
    {
        _box.Focus();
        if (_fullText.Length == 0) { RefreshStatus(); return; }
        _extraLines.Clear();
        _box.SelectAll();
        SetStatus($"All {_fullText.Length} characters selected — drag to narrow it, Ctrl+click a line to pick lines.");
    }

    /// <summary>
    /// Starts the selection on the press itself and tracks it while the pointer moves, so a
    /// short drag inside a small text block still selects exactly what it covers. Double- and
    /// triple-clicks and shift+click are left to the text box, which already does word, line
    /// and extending selections correctly once it knows where the click went.
    /// </summary>
    private void OnBoxPress(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (ctrl)
        {
            var line = LineAtPoint(e.GetPosition(_box));
            if (!line.IsEmpty) ToggleLine(line);
            _box.Focus();
            e.Handled = true;
            return;
        }
        _box.Focus();   // the caret, Ctrl+A and Ctrl+C all need keyboard focus
        if (e.ClickCount == 1 && !shift)
        {
            _extraLines.Clear();
            _anchor = OffsetAtPoint(e.GetPosition(_box));
            _pressAt = e.GetPosition(_box);
            _dragging = true;
            _box.Select(_anchor, 0);
            RefreshStatus();
            e.Handled = true;   // we own this gesture; the text box must not also start one
            return;
        }
        // Double/triple click and shift+click: let the text box select the word, the line, or
        // extend the current selection from its own anchor.
        _extraLines.Clear();
        RefreshStatus();
    }

    private void OnBoxMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return;
        var here = e.GetPosition(_box);
        if (Math.Abs(here.X - _pressAt.X) < DragSlop && Math.Abs(here.Y - _pressAt.Y) < DragSlop) return;
        var range = TextSelection.Clamp(TextRange.Between(_anchor, OffsetAtPoint(here)), _fullText.Length);
        _box.Select(range.Start, range.Length);
        RefreshStatus();
        e.Handled = true;
    }

    private void OnBoxRelease(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        // The press owned the gesture, so the text box never saw it; select here once more so
        // its own bookkeeping (and the visible highlight) matches what the drag covered.
        var range = TextSelection.Clamp(TextRange.Between(_anchor, OffsetAtPoint(e.GetPosition(_box))), _fullText.Length);
        _box.Select(range.Start, range.Length);
        RefreshStatus();
    }

    /// <summary>Adds a recognised line to the selection, or removes it when it is already covered.</summary>
    private void ToggleLine(TextRange line)
    {
        line = TextSelection.Clamp(line, _fullText.Length);
        if (line.IsEmpty) return;
        bool covered = _extraLines.Any(r => r.Start <= line.Start && r.End >= line.End);
        if (covered) _extraLines.RemoveAll(r => r.Start <= line.Start && r.End >= line.End);
        else _extraLines.AddRange(TextSelection.Merge(_extraLines.Append(line)));
        _extraLines.RemoveAll(r => r.IsEmpty);
        // Keep only the lines, merged; the box's own selection is left alone and merged in on read.
        var merged = TextSelection.Merge(_extraLines).ToList();
        _extraLines.Clear();
        _extraLines.AddRange(merged);
        RefreshStatus();
    }

    /// <summary>The character offset nearest a point in the text box, using the real font metrics.</summary>
    private int OffsetAtPoint(Point p)
    {
        if (_fullText.Length == 0) return 0;
        try
        {
            // GetCharacterIndexFromPoint handles wrapped lines and proportional fonts; it returns
            // -1 for a point outside the text, which the caret position answers better.
            int index = _box.GetCharacterIndexFromPoint(p, snapToText: true);
            if (index >= 0) return Math.Min(index, _fullText.Length);
        }
        catch (InvalidOperationException) { /* not laid out yet */ }
        return Math.Clamp(_box.CaretIndex, 0, _fullText.Length);
    }

    /// <summary>The recognised line under a point, or the box line when the point is past the text.</summary>
    private TextRange LineAtPoint(Point p)
    {
        int offset = OffsetAtPoint(p);
        foreach (var span in _lineSpans)
            if (span.Length > 0 && (span.Contains(offset) || offset == span.End)) return span;
        // Empty recognised line or a click past the end: fall back to the text box's own line.
        return TextSelection.Clamp(TextSelection.LineAt(_fullText, offset), _fullText.Length);
    }

    /// <summary>Updates the header count on its own, leaving the guidance line alone.</summary>
    private void ShowCount() =>
        _count.Text = _fullText.Length == 0 ? "nothing recognised" : $"{_fullText.Length} characters";

    private void RefreshStatus()
    {
        ShowCount();
        if (_fullText.Length == 0) { _status.Text = TextRead.EmptyHint(null); return; }
        string describe = TextSelection.Describe(TextSelection.SelectedLength(CurrentRanges()), _fullText.Length);
        if (_extraLines.Count > 0) describe += $" · {_extraLines.Count} line(s) added";
        SetStatus(describe);
    }

    private void SetStatus(string text)
    {
        _status.Text = text;
        try
        {
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(_status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        catch (Exception ex) { Log.Debug("Status announcement skipped: " + ex.Message); }
    }

    // ---- copying ------------------------------------------------------------------------------

    private void CopySelected(bool preferSelection)
    {
        string text = preferSelection ? SelectionForClipboard() : _fullText;
        if (text.Length == 0) { SetStatus("Nothing to copy."); return; }
        if (!ClipboardWriter.SetText(text)) { SetStatus("The clipboard is busy — try again."); return; }
        bool partial = preferSelection && text.Length < _fullText.Length;
        SetStatus(partial ? $"Copied {text.Length} selected characters." : $"Copied all {text.Length} characters.");
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.C && ctrl && shift) { CopySelected(preferSelection: false); e.Handled = true; return; }
        if (e.Key == Key.C && ctrl && _extraLines.Count > 0) { CopySelected(preferSelection: true); e.Handled = true; return; }
        if (e.Key == Key.Insert && ctrl) { CopySelected(preferSelection: true); e.Handled = true; }
    }

    // ---- placement ----------------------------------------------------------------------------

    /// <summary>Centres the window over the capture box in physical pixels, clamped to the box's monitor.</summary>
    private void Place()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var b = _monitor.Bounds;
        double s = _monitor.Scale;
        int w = (int)Math.Min(ActualWidth * s, b.Width - 24);
        int h = (int)Math.Min(ActualHeight * s, b.Height - 24);
        if (w <= 0 || h <= 0) return;
        int x = Math.Clamp(_rect.X + _rect.Width / 2 - w / 2, b.X + 12, Math.Max(b.X + 12, b.Right - w - 12));
        int y = Math.Clamp(_rect.Y + _rect.Height / 2 - h / 2, b.Y + 12, Math.Max(b.Y + 12, b.Bottom - h - 12));
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }
}
