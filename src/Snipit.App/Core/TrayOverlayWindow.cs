using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>Compact search-driven command palette opened by a single tray click.</summary>
internal sealed class TrayOverlayWindow : Window
{
    private readonly TextBox _search = new();
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _placeholder = new();
    private readonly List<(LauncherAction Action, Button Button)> _visible = [];
    private readonly Func<string, (bool Enabled, bool Checked, string Title)> _state;
    private readonly Action<Action> _dispatch;
    private readonly Action<string> _run;
    private int _selected = -1;
    private bool _executing;

    public TrayOverlayWindow(MonitorInfo monitor, int x, int y,
        Func<string, (bool Enabled, bool Checked, string Title)> state,
        Action<Action> dispatch, Action<string> run)
    {
        _state = state; _dispatch = dispatch; _run = run;
        Title = "Snipit command palette";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Segoe UI");
        AutomationProperties.SetName(this, Title);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

        var root = new DockPanel();
        var frame = new Border
        {
            Background = LauncherChrome.Surface, BorderBrush = LauncherChrome.Edge,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11),
            Padding = new Thickness(8), Child = root,
        };
        var searchLayout = new Grid();
        searchLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var searchIcon = LauncherChrome.Icon("\uE721", 15, LauncherChrome.Muted);
        searchIcon.Margin = new Thickness(4, 0, 9, 0);
        searchLayout.Children.Add(searchIcon);
        _search.FontSize = 13;
        _search.Background = Brushes.Transparent;
        _search.Foreground = LauncherChrome.Text;
        _search.CaretBrush = LauncherChrome.Text;
        _search.BorderThickness = new Thickness(0);
        _search.Padding = new Thickness(0, 3, 0, 3);
        _search.VerticalContentAlignment = VerticalAlignment.Center;
        _search.MaxLength = 240;
        AutomationProperties.SetName(_search, "Search commands");
        AutomationProperties.SetHelpText(_search, "Type a command, use the Up or Down arrows, and press Enter to run it. Escape closes the palette.");
        _placeholder.Text = "Search or type a command...";
        _placeholder.Foreground = LauncherChrome.Muted;
        _placeholder.FontSize = 13;
        _placeholder.IsHitTestVisible = false;
        _placeholder.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_search, 1); Grid.SetColumn(_placeholder, 1);
        searchLayout.Children.Add(_search); searchLayout.Children.Add(_placeholder);
        var keyHint = KeyBadge("Ctrl+K");
        Grid.SetColumn(keyHint, 2); searchLayout.Children.Add(keyHint);
        var searchFrame = new Border
        {
            Background = LauncherChrome.Raised, BorderBrush = LauncherChrome.Edge,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 3, 6, 3), Height = 36, Child = searchLayout,
            Margin = new Thickness(0, 0, 0, 5),
        };
        _search.GotKeyboardFocus += (_, _) => searchFrame.BorderBrush = LauncherChrome.Focus;
        _search.LostKeyboardFocus += (_, _) => searchFrame.BorderBrush = LauncherChrome.Edge;
        DockPanel.SetDock(searchFrame, Dock.Top);
        root.Children.Add(searchFrame);
        var footer = new TextBlock
        {
            Text = "↑ ↓  Navigate     Enter  Run     Esc  Close",
            Foreground = LauncherChrome.Muted, FontSize = 11, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 5, 0, 1), TextWrapping = TextWrapping.Wrap,
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        _scroll = new ScrollViewer
        {
            Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        };
        if (!SystemParameters.HighContrast) _scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), LauncherChrome.PaletteScrollBarStyle());
        root.Children.Add(_scroll);
        Content = frame;

        var work = NativeMethods.WorkArea(monitor.Bounds);
        double scale = monitor.Scale > 0 ? monitor.Scale : 1;
        // Seven reference rows on a normal screen; additional actions remain scrollable/searchable.
        var rect = LauncherPlacement.BesideTray(work, scale, x, y, 344, 322);
        LauncherChrome.Place(this, rect, scale);
        _search.TextChanged += (_, _) => Rebuild();
        Rebuild();
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible && !IsActive) Close(); });
        Loaded += (_, _) => _search.Focus();
    }

    private static Border KeyBadge(string value) => new()
    {
        Background = LauncherChrome.Raised, BorderBrush = LauncherChrome.Edge,
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
        Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = value, Foreground = LauncherChrome.Muted, FontSize = 10.5, TextAlignment = TextAlignment.Center },
    };

    private void Rebuild()
    {
        _placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _rows.Children.Clear();
        _visible.Clear();
        foreach (var action in LauncherActions.Palette)
        {
            var state = _state(action.Id);
            string label = action.Id == CommandIds.RecordIntervalToggle ? state.Title.TrimEnd('.') :
                action.Id == CommandIds.CaptureQuickModeToggle ? $"{action.Label} · {(state.Checked ? "On" : "Off")}" : action.Label;
            if (!action.Matches(_search.Text) && !label.Contains(_search.Text, StringComparison.OrdinalIgnoreCase)) continue;
            var button = MakeRow(action, label, state.Enabled);
            _visible.Add((action, button));
            _rows.Children.Add(button);
        }
        _selected = _visible.FindIndex(row => row.Button.IsEnabled);
        if (_visible.Count == 0)
            _rows.Children.Add(new TextBlock
            {
                Text = "No matching commands", Foreground = LauncherChrome.Muted, TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 30, 0, 0), FontSize = 13, TextWrapping = TextWrapping.Wrap,
            });
        _scroll.ScrollToTop();
        RefreshSelection();
    }

    private Button MakeRow(LauncherAction action, string label, bool enabled)
    {
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(31) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = LauncherChrome.Icon(action.Glyph, 17,
            action.Id == CommandIds.RecordScreen && !SystemParameters.HighContrast ? LauncherChrome.BrushOf("#FF7D83") : LauncherChrome.Text);
        layout.Children.Add(icon);
        var text = new TextBlock { Text = label, Foreground = LauncherChrome.Text,
            FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 5, 0) };
        Grid.SetColumn(text, 1); layout.Children.Add(text);
        if (action.Shortcut is int key)
        {
            var badge = KeyBadge($"Ctrl+{key}");
            badge.Margin = new Thickness(0, 0, 5, 0);
            Grid.SetColumn(badge, 2); layout.Children.Add(badge);
        }
        var border = new Border
        {
            Background = LauncherChrome.Surface, BorderBrush = LauncherChrome.Surface,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Child = layout, Padding = new Thickness(1, 0, 1, 0),
        };
        if (!enabled) border.Opacity = 0.55;
        var button = new Button
        {
            Height = 33, Margin = new Thickness(0, 1, 0, 1), Padding = new Thickness(0),
            Template = LauncherChrome.ContentButtonTemplate(), Content = border, IsEnabled = enabled,
            FocusVisualStyle = null, Cursor = Cursors.Hand, ToolTip = action.Help,
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetHelpText(button, action.Help);
        if (action.Shortcut is int number)
            AutomationProperties.SetAcceleratorKey(button, $"Ctrl+{number}");
        button.GotKeyboardFocus += (_, _) => Select(action.Id);
        button.MouseEnter += (_, _) => Select(action.Id);
        button.Click += (_, _) => Execute(action.Id);
        return button;
    }

    private void Select(string id)
    {
        int i = _visible.FindIndex(row => row.Action.Id == id && row.Button.IsEnabled);
        if (i < 0) return;
        _selected = i;
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        for (int i = 0; i < _visible.Count; i++)
        {
            var border = (Border)_visible[i].Button.Content;
            bool selected = i == _selected;
            border.Background = selected ? LauncherChrome.Selection : LauncherChrome.Surface;
            border.BorderBrush = selected ? LauncherChrome.Focus : LauncherChrome.Surface;
            var grid = (Grid)border.Child;
            grid.Children.OfType<TextBlock>().Last().Foreground =
                selected ? LauncherChrome.SelectionText : LauncherChrome.Text;
            if (SystemParameters.HighContrast)
                LauncherChrome.SetIconInk(grid.Children[0], selected ? LauncherChrome.SelectionText : LauncherChrome.Text);
        }
    }

    private void Execute(string id)
    {
        if (_executing || !_state(id).Enabled) return;
        _executing = true;
        // The host closes the palette and flushes DWM before opening a picker or capturing.
        _dispatch(() => _run(id));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K)
        { _search.Focus(); _search.SelectAll(); e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key >= Key.D1 && e.Key <= Key.D7)
        {
            int number = e.Key - Key.D1 + 1;
            var row = _visible.FirstOrDefault(r => r.Action.Shortcut == number && r.Button.IsEnabled);
            if (row.Action is not null) Execute(row.Action.Id);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Up || e.Key == Key.Down)
        {
            int dir = e.Key == Key.Up ? -1 : 1;
            if (_visible.Any(r => r.Button.IsEnabled))
            {
                int i = _selected;
                do { i = (i + dir + _visible.Count) % _visible.Count; } while (!_visible[i].Button.IsEnabled);
                _selected = i;
                RefreshSelection();
                _visible[i].Button.BringIntoView();
                if (!_search.IsKeyboardFocused) _visible[i].Button.Focus();
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (_selected >= 0) Execute(_visible[_selected].Action.Id);
            e.Handled = true;
        }
    }
}
