using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>Pointer-centered capture ring, with accessible Buttons and a compact list on small work areas.</summary>
internal sealed class RadialCaptureLauncherWindow : Window
{
    private readonly List<Button> _buttons = [];
    private readonly Action<Action> _dispatch;
    private readonly Action<string> _run;

    public RadialCaptureLauncherWindow(MonitorInfo monitor, int x, int y, Action<Action> dispatch, Action<string> run,
        IReadOnlyList<string>? toolIds = null, int outerCount = RadialLayout.DefaultOuterCount,
        string? theme = null, string? accent = null)
    {
        _dispatch = dispatch; _run = run;
        var chrome = new LauncherChrome(theme, accent);
        var slots = RadialLayout.Actions(toolIds, outerCount);
        var metrics = RadialMetrics.For(outerCount);
        Title = "Snipit radial capture launcher";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = new FontFamily("Segoe UI");
        AutomationProperties.SetName(this, Title);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

        var work = NativeMethods.WorkArea(monitor.Bounds);
        double scale = monitor.Scale > 0 ? monitor.Scale : 1;
        RectPx rect;
        if (metrics.FitsRing(work, scale))
        {
            var canvas = RadialRingVisual.Build(slots, metrics, chrome, Configure);
            Content = new Viewbox { Stretch = Stretch.Uniform, Child = canvas };
            double shrink = Math.Min(1, Math.Min(work.Width / (metrics.Diameter * scale), work.Height / (metrics.SurfaceHeight * scale)));
            rect = LauncherPlacement.AtPointer(work, scale, x, y, metrics.Diameter * shrink,
                metrics.SurfaceHeight * shrink, metrics.Center * shrink);
        }
        else
        {
            // A real list with the same command IDs and order. No hidden actions, microscopic
            // wedges, or preference changes just because the current display cannot fit a ring.
            Content = CompactList(slots, chrome);
            double width = Math.Min(278, work.Width / scale);
            double height = Math.Min(45 + (slots.Count + 1) * 36, work.Height / scale);
            rect = LauncherPlacement.AtPointer(work, scale, x, y, width, height, height / 2);
        }
        LauncherChrome.Place(this, rect, scale);
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible && !IsActive) Close(); });
        PreviewKeyDown += OnKey;
        Loaded += (_, _) => _buttons[0].Focus();
    }

    private FrameworkElement CompactList(IReadOnlyList<LauncherAction> slots, LauncherChrome chrome)
    {
        'var rows = new StackPanel();
        rows.Children.Add(new TextBlock { Text = "Compact capture menu", FontSize = 12, Foreground = chrome.Muted,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 2, 4, 5),
            ToolTip = "The display work area cannot fit the full radial at a readable size." });'
        foreach (var action in slots.Append(LauncherActions.Primary.Single(a => a.Id == CommandIds.AppSettings)))
        {
            var content = new DockPanel { Margin = new Thickness(6, 0, 6, 0) };
            var icon = chrome.Icon(action.Glyph, 16);
            icon.Margin = new Thickness(4, 0, 7, 0);
            DockPanel.SetDock(icon, Dock.Left); content.Children.Add(icon);
            var caption = new TextBlock { Text = action.Label, FontSize = 13, Foreground = chrome.Text,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            content.Children.Add(caption);
            var button = new Button { Style = chrome.RoundedButtonStyle(), Content = content,
                MinHeight = 32, Margin = new Thickness(1, 2, 1, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            void Refresh()
            {
                Brush ink = button.IsMouseOver || button.IsKeyboardFocused ? chrome.SelectionText : chrome.Text;
                caption.Foreground = ink; LauncherChrome.SetIconInk(icon, ink);
            }
            button.MouseEnter += (_, _) => Refresh(); button.MouseLeave += (_, _) => Refresh();
            button.GotKeyboardFocus += (_, _) => Refresh(); button.LostKeyboardFocus += (_, _) => Refresh();
            Configure(button, action);
            rows.Children.Add(button);
        }
        var scroll = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        return new Border { Background = chrome.Surface, BorderBrush = chrome.Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8), Child = scroll };
    }

    private void Configure(Button button, LauncherAction action)
    {
        button.ToolTip = action.Help;
        AutomationProperties.SetName(button, action.Label);
        AutomationProperties.SetHelpText(button, action.Help);
        KeyboardNavigation.SetTabIndex(button, _buttons.Count);
        _buttons.Add(button);
        button.Click += (_, _) => _dispatch(() => _run(action.Id));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        int delta = e.Key is Key.Left or Key.Up ? -1 : e.Key is Key.Right or Key.Down ? 1 : 0;
        if (delta == 0) return;
        int current = _buttons.FindIndex(b => b.IsKeyboardFocused);
        var next = _buttons[(Math.Max(0, current) + delta + _buttons.Count) % _buttons.Count];
        next.BringIntoView(); next.Focus();
        e.Handled = true;
    }
}
