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
    /// <summary>
    /// Tiles across each card. Four makes every card one or two rows, which keeps the panel a
    /// narrow column (~456 DIP) and its whole length in view above the taskbar on a 768-px
    /// screen. Three was three rows and 946 DIP tall — taller than such a screen, which is why
    /// the bottom of the panel used to be cut off.
    /// </summary>
    private const int Columns = 4;

    private readonly bool _highContrast;
    private readonly List<Button> _tiles = new();
    private readonly ScrollViewer _body;
    private readonly StackPanel _cards;
    private readonly Action<string> _run;
    private readonly double _cardWidth;
    private readonly Func<string, bool> _enabled;
    private readonly Func<string, bool> _isChecked;
    private readonly Func<string, string> _title;

    /// <summary>
    /// Everything above and around the card column, in DIPs: the header row, its margin, the
    /// panel's padding and its border. One number, so the height cap and the window height
    /// cannot disagree about how much room the chrome takes.
    /// </summary>
    private const double Chrome = 28 + 8 + 2 * (TrayOverlayLayout.Gap + 2) + 2;


    public TrayOverlayWindow(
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

        _cardWidth = TrayOverlayLayout.CardWidthFor(Columns);
        _enabled = enabled; _isChecked = isChecked; _title = title;

        // Cards stack in one column: the panel opens beside the tray and grows upwards.
        _cards = new StackPanel { Orientation = Orientation.Vertical, Width = _cardWidth };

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

        // Size to content: a fixed body height is what clipped the last card. The body is a
        // maximum, not a height, and only scrolls when the work area cannot hold every card.
        _body = new ScrollViewer
        {
            Width = _cardWidth,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _cards,
            Focusable = false,
        };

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
        layout.Children.Add(_body);
        Content = root;

        // Build and size before the first frame: Show() would otherwise paint the panel at the
        // default window size for a moment.
        BuildCards();
        Place(IntPtr.Zero);

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible && !IsActive) Close(); });
        Loaded += (_, _) =>
        {
            Place(new WindowInteropHelper(this).Handle);
            _tiles.FirstOrDefault(t => t.IsEnabled)?.Focus();
        };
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
            Margin = new Thickness(TrayOverlayLayout.TileMargin),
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

    /// <summary>
    /// Builds the card column: each card is its section's tiles in a <see cref="WrapPanel"/>,
    /// the cards stacked vertically, so the panel is one narrow column that grows upwards beside
    /// the tray instead of a wide grid of cards.
    /// </summary>
    private void BuildCards()
    {
        var sections = TrayOverlayLayout.Sections();
        for (int i = 0; i < sections.Count; i++)
        {
            string section = sections[i];
            var cardTiles = new WrapPanel { Width = TrayOverlayLayout.TilesWidth(Columns) };
            foreach (var tile in TrayOverlayLayout.Section(section))
            {
                var button = MakeTile(tile, _enabled(tile.Id), _isChecked(tile.Id), _title(tile.Id));
                _tiles.Add(button);
                cardTiles.Children.Add(button);
            }
            var card = new StackPanel();
            card.Children.Add(new TextBlock
            {
                Text = section.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                Foreground = _highContrast ? SystemColors.GrayTextBrush : TesselTheme.Muted,
                // The title row is CardTitle tall including its 6 px gap to the tiles, so the
                // card's height is exactly what TrayOverlayLayout.CardSize reports.
                Height = TrayOverlayLayout.CardTitle - 6,
                Margin = new Thickness(3, 0, 0, 6),
                VerticalAlignment = VerticalAlignment.Center,
            });
            card.Children.Add(cardTiles);
            var frame = new Border
            {
                Background = _highContrast ? SystemColors.WindowBrush : TesselTheme.Raised,
                BorderBrush = _highContrast ? SystemColors.WindowTextBrush : TesselTheme.Edge,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(TrayOverlayLayout.CardPadding),
                Child = card,
                // The gap belongs between cards, not under the last one: PanelHeight counts
                // exactly (cards − 1) gaps, and the window is sized from that number.
                Margin = new Thickness(0, 0, 0, i == sections.Count - 1 ? 0 : TrayOverlayLayout.CardGap),
            };
            if (!_highContrast)
                // Kept inside the panel's 10 DIP padding, so the shadow is not cut off by the window edge.
                frame.Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Opacity = 0.3, Color = Colors.Black };
            _cards.Children.Add(frame);
        }
    }

    /// <summary>
    /// Sizes and places the panel beside the tray, on the monitor the pointer (and tray) is on,
    /// inside that monitor's work area (the screen minus the taskbar). The panel is one card
    /// column wide and grows upwards from the tray; on a work area too short to hold every card
    /// the column scrolls, which is the only case where anything can be off-screen — and then
    /// its own scrollbar keeps it reachable.
    /// </summary>
    /// <param name="handle">The window handle when there is one, so the pixel rectangle can be applied.</param>
    private void Place(IntPtr handle)
    {
        var monitors = MonitorEnumerator.Refresh();
        var (cursorX, cursorY) = MonitorEnumerator.CursorPos();
        var monitor = VirtualDesktop.MonitorAt(monitors, cursorX, cursorY) ?? monitors.FirstOrDefault();
        var bounds = NativeMethods.WorkArea(monitor?.Bounds ?? new RectPx(0, 0, 1920, 1080));
        double scale = monitor?.Scale is > 0 and var s ? s : 1;

        // Room for cards: the work area, minus the panel's own chrome and 8 px top and bottom.
        double availableDip = Math.Max(120, bounds.Height / scale - Chrome - 16);
        double contentHeight = TrayOverlayLayout.PanelHeight(_cardWidth);
        bool scroll = contentHeight > availableDip;

        // The column is a fixed width. When it has to scroll, widen the body by the scrollbar
        // so the scrollbar does not squeeze the tiles underneath it.
        double bodyWidth = _cardWidth + (scroll ? SystemParameters.VerticalScrollBarWidth : 0);
        _body.Width = bodyWidth;
        _body.VerticalScrollBarVisibility = scroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        double visibleHeight = Math.Min(contentHeight, availableDip);
        // A fixed body height would clip the cards (the bug this panel shipped with); a maximum
        // lets it be exactly as tall as its content when there is room, and scroll when not.
        _body.MaxHeight = availableDip;

        double widthDip = Math.Ceiling(bodyWidth + 2 * (TrayOverlayLayout.Gap + 2) + TrayOverlayLayout.CardBorder);
        double heightDip = Math.Ceiling(Chrome + visibleHeight);
        if (widthDip <= 0 || heightDip <= 0) return;

        // Set the WPF size too, so the panel is right on its first frame (Show() would otherwise
        // paint at the default size) and stays right if it is shown again.
        Width = widthDip;
        Height = heightDip;

        int width = (int)Math.Round(widthDip * scale), height = (int)Math.Round(heightDip * scale);
        if (width <= 0 || height <= 0) return;
        int left = Math.Clamp(cursorX - width / 2, bounds.X + 8, Math.Max(bounds.X + 8, bounds.Right - width - 8));
        int top = Math.Max(bounds.Y + 8, bounds.Bottom - height - 8);
        Left = left / scale;
        Top = top / scale;

        if (handle != IntPtr.Zero)
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, left, top, width, height,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }
}
