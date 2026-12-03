using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>
/// The Text mode's answer surface: the text recognised inside the capture box,
/// selectable in place, styled like the capture toolbar (Carmine raised surface).
/// The whole recognised text is already on the clipboard when the window opens;
/// selecting part of it and pressing Copy selection puts just that part back.
/// Esc closes.
/// </summary>
internal sealed class TextSelectWindow : Window
{
    private readonly MonitorInfo _monitor;
    private readonly RectPx _rect;
    private readonly TextBox _box = new()
    {
        IsReadOnly = true,
        IsReadOnlyCaretVisible = true,
        TextWrapping = TextWrapping.Wrap,
        AcceptsReturn = true,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalContentAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, 10, 0, 10),
    };
    private readonly TextBlock _status = new() { TextTrimming = TextTrimming.CharacterEllipsis, Tag = EditorChrome.Keep };

    public TextSelectWindow(string text, RectPx rect, IReadOnlyList<MonitorInfo> monitors, bool autoCopied)
    {
        _rect = rect;
        _monitor = VirtualDesktop.MonitorAt(monitors, rect.X + rect.Width / 2, rect.Y + rect.Height / 2)
                   ?? (monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0]);

        Title = "Snipit — captured text";
        Width = 460; Height = 420;
        MinWidth = 320; MinHeight = 180;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // A first guess at the on-screen spot; Place() pins it to physical pixels once shown.
        double s = _monitor.Scale;
        var b = _monitor.Bounds;
        Left = Math.Max(0, (rect.X - b.X) / s + b.X / s - Width / 2);
        Top = Math.Max(0, (rect.Y - b.Y) / s + b.Y / s - Height / 2);
        Topmost = true;
        ShowInTaskbar = false;
        System.Windows.Automation.AutomationProperties.SetName(this, "Snipit captured text");

        var heading = new TextBlock { Text = "Captured text", FontSize = 15, FontWeight = FontWeights.SemiBold };
        var count = new TextBlock
        {
            Text = text.Length == 0 ? "nothing recognised" : $"{text.Length} characters",
            Foreground = TesselTheme.Muted, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Tag = EditorChrome.Keep,
        };
        var headerRow = new DockPanel();
        DockPanel.SetDock(count, Dock.Right);
        headerRow.Children.Add(count);
        headerRow.Children.Add(heading);

        _box.Text = text;

        _status.Text = StatusFor(text, autoCopied);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var copy = new Button { Content = "Copy selection", ToolTip = "Copy the text selected in the box, or everything when nothing is selected." };
        var copyAll = new Button { Content = "Copy all", ToolTip = "Copy the whole recognised text.", Margin = new Thickness(8, 0, 0, 0) };
        var close = new Button { Content = "Close", IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        if (text.Length == 0) { copy.IsEnabled = false; copyAll.IsEnabled = false; }
        copy.Click += (_, _) => CopySelected(preferSelection: true);
        copyAll.Click += (_, _) => CopySelected(preferSelection: false);
        close.Click += (_, _) => Close();
        buttons.Children.Add(copy);
        buttons.Children.Add(copyAll);
        buttons.Children.Add(close);

        var footer = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(_status);

        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(headerRow, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(headerRow);
        root.Children.Add(footer);
        root.Children.Add(_box);
        Content = root;
        TesselTheme.Apply(this);

        Loaded += (_, _) =>
        {
            Dispatcher.BeginInvoke(Place, System.Windows.Threading.DispatcherPriority.Loaded);
            _box.Focus();
            _box.SelectAll();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    private static string StatusFor(string text, bool autoCopied) => text.Length == 0
        ? "No text was recognised in the box. Try a bigger box, or check that an OCR language is installed."
        : autoCopied ? "The whole text is on the clipboard — select part of it and Copy selection to narrow it."
        : "Select the text you want, then Copy selection (Ctrl+C works too).";

    private void CopySelected(bool preferSelection)
    {
        string text = _box.Text;
        if (preferSelection && !string.IsNullOrWhiteSpace(_box.SelectedText)) text = _box.SelectedText;
        if (text.Length == 0) { _status.Text = "Nothing to copy."; return; }
        _status.Text = ClipboardWriter.SetText(text)
            ? $"Copied {text.Length} characters."
            : "The clipboard is busy — try again.";
    }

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
