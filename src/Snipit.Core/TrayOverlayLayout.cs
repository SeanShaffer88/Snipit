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
    /// <summary>Column and gap metrics, in device-independent units, shared with the window's styling.</summary>
    public const double TileWidth = 96, TileHeight = 84, Gap = 8, CardPadding = 12, CardGap = 14, CardTitle = 22;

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
        new(CommandIds.CaptureScrolling, "Scrolling", "\uE74A", "Capture", Tooltip: "Capture a scrolling window or page as one tall image."),
        new(CommandIds.CaptureColor, "Colour", "\uE790", "Capture", Tooltip: "Pick a colour from the screen and copy its code."),

        // Record
        new(CommandIds.RecordScreen, "Record", "\uE7C8", "Record", Quick: true, Tooltip: "Record this screen to a video."),
        new(CommandIds.RecordIntervalToggle, "Interval", "\uE916", "Record", Tooltip: "Start or stop interval capture (a frame every few seconds)."),
        new(CommandIds.RecordExport, "Convert", "\uE8B5", "Record", Tooltip: "Convert or export a finished recording."),

        // Library
        new(CommandIds.LibraryOpenImage, "Open image", "\uE8B7", "Library", Tooltip: "Open an image file from disk in the editor."),
        new(CommandIds.LibraryOpenOutput, "Output folder", "\uE838", "Library", Tooltip: "Open the folder captures are saved to."),
        new(CommandIds.LibraryOpenLog, "Log folder", "\uE9D9", "Library", Tooltip: "Open the folder Snipit writes its log to."),
        new(CommandIds.LibraryImagesPdf, "Make a PDF", "\uE8A5", "Library", Tooltip: "Combine several images into one PDF."),

        // App (the menu item that opens this panel is the way back to it, so it is menu-only)
        new(CommandIds.AppSettings, "Settings", "\uE713", "App", Quick: true, Tooltip: "Change output, recording, workflow and privacy settings."),
        new(CommandIds.AppPrintScreenBack, "Print Screen", "\uE76D", "App", Tooltip: "Hand Print Screen back to Windows (run this before uninstalling)."),
        new(CommandIds.AppHideTray, "Hide tray icon", "\uE890", "App", Tooltip: "Hide the tray icon; run Snipit again to bring it back."),
        new(CommandIds.AppExit, "Exit", "\uE711", "App", Tooltip: "Quit Snipit and release Print Screen."),
    };

    /// <summary>
    /// Menu-only entries: the panel opener, the Print Screen behaviour, the Quick Mode toggle,
    /// Recent captures and Stop (a live state). Everything else moved to the panel.
    /// </summary>
    private static readonly string[] NotTiles =
    {
        CommandIds.ShowLauncher, CommandIds.CapturePrintScreen, CommandIds.CaptureQuickModeToggle,
        CommandIds.LibraryRecent, CommandIds.RecordStop,
    };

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

    /// <summary>Columns of tiles that fit a card of the given width (at least one).</summary>
    public static int Columns(double cardWidth) =>
        Math.Max(1, (int)Math.Floor((Math.Max(0, cardWidth) - 2 * CardPadding + Gap) / (TileWidth + Gap)));

    /// <summary>The size of one card: enough for its tiles at the card's column count.</summary>
    public static (double Width, double Height) CardSize(int tileCount, double width)
    {
        int columns = Columns(width);
        int rows = Math.Max(1, (int)Math.Ceiling(Math.Max(0, tileCount) / (double)columns));
        return (width, CardTitle + rows * TileHeight + Math.Max(0, rows - 1) * Gap + 2 * CardPadding);
    }

    /// <summary>
    /// The whole panel's height for a card grid: every section is one horizontal row of cards,
    /// so the height is the tallest card per row plus the gaps between rows.
    /// </summary>
    public static double PanelHeight(double cardWidth, int maxCardsPerRow = 3)
    {
        int columns = Math.Max(1, maxCardsPerRow);
        double total = 0;
        var sections = Sections();
        for (int start = 0; start < sections.Count; start += columns)
        {
            double tallest = 0;
            for (int i = start; i < Math.Min(sections.Count, start + columns); i++)
                tallest = Math.Max(tallest, CardSize(Section(sections[i]).Count, cardWidth).Height);
            total += tallest;
        }
        int rows = (int)Math.Ceiling(sections.Count / (double)columns);
        return total + Math.Max(0, rows - 1) * CardGap;
    }
}
