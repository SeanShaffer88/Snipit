using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>
/// The tray's primary surface: a borderless card grid of the app's commands, opened by a
/// single click on the tray icon. It replaces the long context menu with tiles grouped into
/// cards (Capture, Record, Library, App), each with its icon, label and tooltip, plus a few
/// header chips (Quick Mode, Recent captures, the menu) for the actions that stay close at
/// hand. High Contrast keeps the system colours and plain focus rectangles.
/// </summary>
/// <remarks>
/// The panel is a hover launcher, not a dialog: it is topmost, closes on focus loss, Esc, or
/// after running a tile, and is excluded from screen captures so it never lands in a capture
/// started from it. It is deliberately independent of the capture overlay — it never touches
/// the pickers, the input hook or the overlay host; it only runs command ids.
/// </remarks>
internal sealed class TrayOverlayWindow : Window
{
    private const double CardWidth = 3 * TrayOverlayLayout.TileWidth + 2 * TrayOverlayLayout.Gap
                                   + 2 * TrayOverlayLayout.CardPadding + 2;

    private readonly bool _highContrast;
    private readonly List<Button> _tiles = new();
    private readonly Action<string> _run;


    public TrayOverlayWindow(IReadOnlyList<TrayTile> tiles, IReadOnlyList<string> sections,
        Func<string, bool> enabled, Func<string, bool> isChecked, Func<string, string> title,
        Action<string> run, Action openMenu, Func<bool> quickMode, Action toggleQuickMode)
    {
        _run = run;
        _highContrast = SystemParameters.HighContrast;
        Title = "Snipit panel";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = !_highContrast;
        Background = Brushes.Transparent;
        AutomationProperties.SetName(this, "Snipit panel");

        int cardsPerRow = Math.Min(Math.Max(1, sections.Count), 2);
        double contentWidth = cardsPerRow * (CardWidth + TrayOverlayLayout.CardGap) - TrayOverlayLayout.CardGap;
        double contentHeight = TrayOverlayLayout.PanelHeight(CardWidth, cardsPerRow);

        var cards = new WrapPanel { Orientation = Orientation.Horizontal, Width = contentWidth };
        foreach (string section in sections)
        {
            var cardTiles = new WrapPanel();
            foreach (var tile in tiles.Where(t => t.Section == section))
            {
                var button = MakeTile(tile, enabled(tile.Id), isChecked(tile.Id), title(tile.Id));
                _tiles.Add(button);
                cardTiles.Children.Add(button);
            }
            var card = new StackPanel { Margin = new Thickness(0, 0, TrayOverlayLayout.CardGap, TrayOverlayLayout.CardGap) };
            card.Children.Add(new TextBlock
            {
                Text = section.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                Foreground = _highContrast ? SystemColors.GrayTextBrush : TesselTheme.Muted,
                Margin = new Thickness(3, 0, 0, 6),
            });
            card.Children.Add(cardTiles);
            var frame = new Border
            {
                Background = _highContrast ? SystemColors.WindowBrush : TesselTheme.Raised,
                BorderBrush = _highContrast ? SystemColors.WindowTextBrush : TesselTheme.Edge,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(TrayOverlayLayout.CardPadding, 10, TrayOverlayLayout.CardPadding, 4),
                Child = card,
            };
            if (!_highContrast)
                frame.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.35, Color = Colors.Black };
            cards.Children.Add(frame);
        }

        var quick = CheckChip("Quick Mode", "Capture the full-screen target straight away: no toolbox, no countdown.");
        quick.IsChecked = quickMode();
        quick.Click += (_, _) => { toggleQuickMode(); quick.IsChecked = quickMode(); };
        var menu = PlainChip("Tray menu…", "Open the compact tray menu, with Recent captures (right-clicking the tray icon does the same).");
        menu.Click += (_, _) => { TileRan?.Invoke(); openMenu(); };

        var header = new DockPanel { Margin = new Thickness(4, 0, 4, 8) };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(quick); right.Children.Add(menu);
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        header.Children.Add(new TextBlock
        {
            Text = "Snipit", FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = _highContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground, Margin = new Thickness(4, 0, 0, 0),
        });

        var body = new DockPanel { Width = contentWidth, Height = contentHeight };
        body.Children.Add(cards);

        var root = new Border
        {
            Background = _highContrast ? SystemColors.WindowBrush : TesselTheme.Surface,
            BorderBrush = _highContrast ? SystemColors.WindowTextBrush : TesselTheme.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(TrayOverlayLayout.Gap + 2),
            Child = new DockPanel
            {
                LastChildFill = true,
            },
        };
        var layout = (DockPanel)root.Child;
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(body);
        Content = root;

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible && !IsActive) Close(); });
        Loaded += (_, _) => { Place(); _tiles.FirstOrDefault(t => t.IsEnabled)?.Focus(); };
        SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            // Never in a capture: the panel is a launcher, and a capture started from a tile
            // must not photograph it.
            NativeMethods.SetWindowDisplayAffinity(handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        };
    }

    /// <summary>Raised before a tile (or the Recent capture chip) runs, so the host can close the panel.</summary>
    public event Action? TileRan;

    /// <summary>The panel's own chrome colours, shared with the tray menu theme.</summary>
    private Button MakeTile(TrayTile tile, bool enabled, bool checkedOn, string label)
    {
        var content = new StackPanel { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new TextBlock
        {
            Text = tile.Glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = _highContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground,
        });
        content.Children.Add(new TextBlock
        {
            Text = label, FontSize = 11, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
            Foreground = _highContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground,
        });
        var button = new Button
        {
            Content = content,
            Width = TrayOverlayLayout.TileWidth, Height = TrayOverlayLayout.TileHeight,
            Margin = new Thickness(TrayOverlayLayout.Gap / 2 - 1),
            Padding = new Thickness(4), Tag = EditorChrome.Keep,
            IsEnabled = enabled, ToolTip = tile.Description,
            Background = _highContrast ? SystemColors.WindowBrush : TesselTheme.Surface,
            BorderBrush = _highContrast ? SystemColors.WindowTextBrush : (checkedOn ? TesselTheme.Focus : TesselTheme.Edge),
            BorderThickness = new Thickness(checkedOn ? 2 : 1),
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetHelpText(button, checkedOn ? tile.Description + " On." : tile.Description);
        button.Click += (_, _) => { TileRan?.Invoke(); Close(); _run(tile.Id); };
        return button;
    }

    /// <summary>A header pill with an on/off state (Quick Mode).</summary>
    private ToggleButton CheckChip(string label, string tip)
    {
        var chip = new ToggleButton { Content = label };
        StyleChip(chip, tip);
        return chip;
    }

    /// <summary>A header pill that just runs something (the compact menu opener).</summary>
    private Button PlainChip(string label, string tip)
    {
        var chip = new Button { Content = label };
        StyleChip(chip, tip);
        return chip;
    }

    /// <summary>The shared look of a header pill: small, quiet, bordered, and focusable for Tab.</summary>
    private void StyleChip(ButtonBase chip, string tip)
    {
        chip.Height = 24;
        chip.Padding = new Thickness(9, 0, 9, 0);
        chip.Margin = new Thickness(6, 2, 0, 2);
        chip.FontSize = 11;
        chip.Tag = EditorChrome.Keep;
        chip.ToolTip = tip;
        chip.Focusable = true;
        chip.Foreground = _highContrast ? SystemColors.WindowTextBrush : TesselTheme.Muted;
        chip.Background = Brushes.Transparent;
        chip.BorderBrush = _highContrast ? SystemColors.WindowTextBrush : TesselTheme.Edge;
        chip.BorderThickness = new Thickness(1);
    }

    /// <summary>Arrow keys and Tab walk the tiles in reading order; Esc closes.</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        if (_tiles.Count == 0) return;
        int current = _tiles.IndexOf(_tiles.FirstOrDefault(t => t.IsKeyboardFocused)!);
        bool back = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 || e.Key == Key.Left || e.Key == Key.Up;
        bool forward = e.Key == Key.Tab || e.Key == Key.Right || e.Key == Key.Down;
        if (!back && !forward) return;
        int next = current < 0 ? 0 : (current + (forward ? 1 : -1) + _tiles.Count) % _tiles.Count;
        _tiles[next].Focus();
        e.Handled = true;
    }

    /// <summary>Places the panel above the tray, on the monitor the pointer (and tray) is on.</summary>
    private void Place()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var monitors = MonitorEnumerator.Refresh();
        var (x, y) = MonitorEnumerator.CursorPos();
        var monitor = VirtualDesktop.MonitorAt(monitors, x, y) ?? monitors.FirstOrDefault();
        var bounds = monitor?.Bounds ?? new RectPx(0, 0, 1920, 1080);
        double scale = monitor?.Scale is > 0 and var s ? s : 1;
        int width = (int)Math.Round(ActualWidth * scale), height = (int)Math.Round(ActualHeight * scale);
        int left = Math.Clamp(x - width / 2, bounds.X + 8, Math.Max(bounds.X + 8, bounds.Right - width - 8));
        int top = Math.Max(bounds.Y + 8, bounds.Bottom - height - 8);
        NativeMethods.SetWindowPos(handle, IntPtr.Zero, left, top, width, height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }
}
