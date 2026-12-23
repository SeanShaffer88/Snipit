namespace Snipit.Core;

/// <summary>One tile in the tray overlay: a command id, its label, its icon glyph and how it is placed.</summary>
/// <param name="Id">The stable command id the tile runs (see <see cref="CommandIds"/>).</param>
/// <param name="Label">The short label under the icon (keep to 14 characters so it fits a tile).</param>
/// <param name="Tooltip">The full description, shown on hover and spoken by Narrator.</param>
/// <param name="Glyph">A Segoe MDL2 Assets character.</param>
/// <param name="Section">The card the tile belongs to ("Capture", "Record", …).</param>
/// <param name="Quick">Also offered in the tray menu (the few most-used actions).</param>
public sealed record TrayTile(string Id, string Label, string Glyph, string Section, bool Quick = false, string? Tooltip = null)
{
    /// <summary>What hover and assistive tech announce: the tooltip, or the label when a tile has none.</summary>
    public string Description => string.IsNullOrWhiteSpace(Tooltip) ? Label : Tooltip;
}

/// <summary>
/// The tray overlay's content and geometry (Core, no Windows): which commands the panel
/// shows, which of them the tray menu keeps, and the card grid the window lays out. The
/// overlay is the tray's primary surface — a single click opens it — while the tray menu
/// keeps only the handful of actions worth a right-click.
/// </summary>
public static class TrayOverlayLayout
{
    /// <summary>
    /// Column and gap metrics, in device-independent units, shared with the window's styling.
    /// <see cref="CardTitle"/> is the whole title row, including the gap under it; a card's
    /// height is its border (2) + padding (<see cref="CardPadding"/> a side) + this + its rows.
    /// The tile is 78 tall rather than 84 so the whole panel — four cards, five tile rows —
    /// fits above the taskbar on a 768-px screen without scrolling.
    /// </summary>
    public const double TileWidth = 96, TileHeight = 78, Gap = 8, CardPadding = 12, CardGap = 12, CardTitle = 20;

    /// <summary>
    /// The margin the window puts on each side of a tile (<see cref="Gap"/> / 2 − 1). It is part
    /// of a tile's footprint: measuring tiles at <see cref="TileWidth"/> alone made the column
    /// count one too high and the cards too short, which is what clipped the bottom row.
    /// </summary>
    public const double TileMargin = Gap / 2 - 1;

    /// <summary>Horizontal distance between two tile origins inside a card.</summary>
    public const double TileStepX = TileWidth + 2 * TileMargin;

    /// <summary>
    /// The inner width a card needs for its column count: the tiles' full footprints and
    /// nothing else. The window sizes each card's tile panel to exactly this, so the wrap can
    /// never put one tile fewer on a row than <see cref="Columns"/> says.
    /// </summary>
    public static double TilesWidth(int columns) => Math.Max(1, columns) * TileStepX;

    /// <summary>Vertical distance between two tile rows inside a card.</summary>
    public const double TileStepY = TileHeight + 2 * TileMargin;

    /// <summary>The width of a card holding <paramref name="columns"/> tiles across (border included).</summary>
    public static double CardWidthFor(int columns) =>
        Math.Max(1, columns) * TileStepX + 2 * CardPadding + 2;

    /// <summary>
    /// The overlay's catalog. One tile per user-facing action, grouped into cards; the last
    /// card holds the app-level entries. Order is the order on screen.
    /// </summary>
    public static IReadOnlyList<TrayTile> Tiles { get; } = new TrayTile[]
    {
        // Capture
        new(CommandIds.CaptureToolbox, "Capture", "\uE722", "Capture", Quick: true, Tooltip: "Open the capture toolbox on this screen (Print Screen does the same)."),
        new(CommandIds.CaptureFullScreen, "This screen", "\uE7F4", "Capture", Tooltip: "Capture the monitor the pointer is on, straight away."),
        new(CommandIds.CaptureAllScreens, "All screens", "\uE7F8", "Capture", Quick: true, Tooltip: "Capture every monitor as one image."),
        new(CommandIds.CaptureRepeatLast, "Repeat last", "\uE72C", "Capture", Tooltip: "Capture the same rectangle as last time."),
        new(CommandIds.CapturePresetRegion, "Preset area", "\uE7C4", "Capture", Tooltip: "Capture the saved preset rectangle."),
        new(CommandIds.CaptureText, "Copy text", "\uE8D2", "Capture", Tooltip: "Pick a region and copy the text recognised in it."),
        new(CommandIds.CaptureScrolling, "Scrolling", "\uE74A", "Capture", Quick: true, Tooltip: "Capture a scrolling window or page as one tall image."),
        new(CommandIds.CaptureColor, "Colour", "\uE790", "Capture", Tooltip: "Pick a colour from the screen and copy its code."),

        // Record
        new(CommandIds.RecordScreen, "Record", "\uE7C8", "Record", Quick: true, Tooltip: "Record this screen to a video."),
        new(CommandIds.RecordIntervalToggle, "Interval", "\uE916", "Record", Tooltip: "Start or stop interval capture (a frame every few seconds)."),
        new(CommandIds.RecordExport, "Convert", "\uE8B5", "Record", Tooltip: "Convert or export a finished recording."),

        // Library
        new(CommandIds.LibraryBrowse, "Find captures", "\uE721", "Library", Tooltip: "Find captures by name, tag or text in an image."),
        new(CommandIds.LibraryOpenImage, "Open image", "\uE8B7", "Library", Tooltip: "Open an image file from disk in the editor."),
        new(CommandIds.LibraryOpenLog, "Log folder", "\uE9D9", "Library", Tooltip: "Open the folder Snipit writes its log to."),
        new(CommandIds.LibraryImagesPdf, "Make a PDF", "\uE8A5", "Library", Tooltip: "Combine several images into one PDF."),

        // App (the menu item that opens this panel is the way back to it, so it is menu-only)
        new(CommandIds.AppSettings, "Settings", "\uE713", "App", Quick: true, Tooltip: "Change output, recording, workflow and privacy settings."),
        new(CommandIds.AppPrintScreenBack, "Print Screen", "\uE76D", "App", Tooltip: "Hand Print Screen back to Windows (run this before uninstalling)."),
        new(CommandIds.AppHideTray, "Hide tray icon", "\uE890", "App", Tooltip: "Hide the tray icon; run Snipit again to bring it back."),
    };

    /// <summary>
    /// Menu-only entries: the panel opener, the Print Screen behaviour, the Quick Mode toggle,
    /// Recent captures, Stop (a live state) and Exit. Everything else moved to the panel. Exit
    /// stays here because it is the one action a user looks for in a tray menu even when the
    /// panel will not open — a hidden or missing tray icon must never be the reason they cannot
    /// leave the app.
    /// </summary>
    private static readonly string[] NotTiles =
    {
        CommandIds.ShowLauncher, CommandIds.CapturePrintScreen, CommandIds.CaptureQuickModeToggle,
        CommandIds.MeasureArea, CommandIds.ScheduleStill, CommandIds.LibraryRecent, CommandIds.LibraryNewWhiteboard, CommandIds.RecordStop, CommandIds.AppExit,
    };

    /// <summary>
    /// Menu rows that come last, in this order, after the categorized commands: leaving is a
    /// footer, not one more entry under "App".
    /// </summary>
    public static IReadOnlyList<string> MenuFooter { get; } = new[] { CommandIds.AppExit };

    /// <summary>Whether a menu-only command is drawn in the footer rather than in its category.</summary>
    public static bool IsMenuFooter(string commandId) => MenuFooter.Contains(commandId);

    /// <summary>The tiles of one card, in catalog order.</summary>
    public static IReadOnlyList<TrayTile> Section(string section) =>
        Tiles.Where(t => t.Section == section).ToList();

    /// <summary>The card titles in first-appearance order.</summary>
    public static IReadOnlyList<string> Sections() =>
        Tiles.Select(t => t.Section).Distinct().ToList();

    /// <summary>The tiles that also stay in the tray menu (Quick Mode is a toggle, added separately).</summary>
    public static IReadOnlyList<TrayTile> QuickTiles() => Tiles.Where(t => t.Quick).ToList();

    /// <summary>
    /// Whether a registered command gets a tile. The overlay and the tray menu are decoupled
    /// presentations of the same catalog: a command is in exactly one of them for the actions
    /// that matter, and the overlay is where everything else now lives.
    /// </summary>
    public static bool HasTile(string commandId) => Tiles.Any(t => t.Id == commandId);

    /// <summary>Commands that stay in the tray menu: the few quick actions, the overlay opener, Recent captures, Stop recording and the Quick Mode toggle.</summary>
    public static bool StaysInTrayMenu(string commandId) =>
        HasTile(commandId) ? Tiles.First(t => t.Id == commandId).Quick : NotTiles.Contains(commandId);

    /// <summary>Columns of tiles that fit inside a card of the given width (at least one).</summary>
    public static int Columns(double cardWidth)
    {
        double inner = Math.Max(0, cardWidth) - 2 * CardPadding - 2;   // minus the card's border
        return Math.Max(1, (int)Math.Floor((inner + 2 * TileMargin) / TileStepX));
    }

    /// <summary>
    /// The size of one card: its border, its padding, its title row and the rows of tiles it
    /// needs at its column count. The window uses the same border, padding and title height, so
    /// this is the card's real height and the panel is never padded with empty space.
    /// </summary>
    public static (double Width, double Height) CardSize(int tileCount, double width)
    {
        int columns = Columns(width);
        int rows = Math.Max(1, (int)Math.Ceiling(Math.Max(0, tileCount) / (double)columns));
        return (width, CardBorder + CardTitle + rows * TileStepY + 2 * CardPadding);
    }

    /// <summary>A card's 1 px border on both sides.</summary>
    public const double CardBorder = 2;

    /// <summary>
    /// The whole panel's height: the cards are one vertical column (the panel opens beside the
    /// tray and grows upwards), so the height is the sum of every card plus the gaps between
    /// them. Nothing is ever measured as "one row of cards" and then drawn as four.
    /// </summary>
    public static double PanelHeight(double cardWidth)
    {
        var sections = Sections();
        double total = 0;
        foreach (string section in sections) total += CardSize(Section(section).Count, cardWidth).Height;
        return total + Math.Max(0, sections.Count - 1) * CardGap;
    }

    /// <summary>
    /// The window width one card column needs. The card already carries its own border and
    /// padding; the extra is the panel's outer padding (<see cref="Gap"/> + 2 a side) and its
    /// border, nothing else — the panel is a narrow strip, not a grid.
    /// </summary>
    public static double PanelWidth(double cardWidth) => cardWidth + 2 * (Gap + 2) + 2;
}
