namespace Snipit.Core;

/// <summary>
/// Stable ids for every user-facing action: tray menu items, launcher tiles, the Print
/// Screen hotkey and the mode-bar entries. One shared source of truth, so a capability
/// can be renamed, re-keyed or replaced without hunting down string literals, and so a
/// headless test can assert the catalog is complete and collision-free.
/// </summary>
public static class CommandIds
{
    // Capture
    public const string ShowLauncher = "app.launcher.show";
    public const string CaptureOpen = "capture.open";
    public const string CaptureToolbox = "capture.toolbox";
    public const string CaptureRegion = "capture.region";
    public const string CaptureWindow = "capture.window";
    public const string CaptureMenu = "capture.menu";
    public const string CaptureQuickModeToggle = "capture.quickmode.toggle";
    public const string CaptureText = "capture.text";
    public const string CaptureScrolling = "capture.scrolling";
    public const string CaptureColor = "capture.color";
    public const string MeasureArea = "capture.measure";
    public const string ScheduleStill = "capture.schedule";
    public const string CaptureFullScreen = "capture.fullscreen";
    public const string CaptureAllScreens = "capture.allscreens";
    public const string CaptureRepeatLast = "capture.repeat";
    public const string CapturePresetRegion = "capture.preset";
    public const string CapturePrintScreen = "capture.printscreen";

    // Record
    public const string RecordAudioOptions = "record.audio.options";
    public const string RecordScreen = "record.screen";
    public const string RecordIntervalToggle = "record.interval.toggle";
    public const string RecordStop = "record.stop";
    public const string RecordExport = "record.export";

    // Library
    public const string LibraryRecent = "library.recent";
    public const string LibraryBrowse = "library.browse";
    public const string LibraryOpenImage = "library.openimage";
    public const string LibraryNewWhiteboard = "library.whiteboard";
    public const string LibraryOpenOutput = "library.output";
    public const string LibraryOpenLog = "library.log";
    public const string LibraryImagesPdf = "library.images.pdf";

    // App
    public const string AppSettings = "app.settings";
    public const string AppHideTray = "app.tray.hide";
    public const string AppPrintScreenBack = "app.printscreen.giveback";
    public const string AppExit = "app.exit";
}

/// <summary>The catalog entry for one user-facing command. UI-free: the host app binds it to menus, tiles and keys.</summary>
public sealed record CommandDef(string Id, string Title, string Category, string? Description = null, string? KeyHint = null);

/// <summary>
/// The command catalog. Registration is the contract: ids are unique (a duplicate
/// registration returns false and is reported by the host), categories group commands for
/// menus, and insertion order is preserved so menus render predictably. The catalog never
/// executes anything — the host app's runner owns handlers and failure isolation.
/// </summary>
public sealed class CommandRegistry
{
    private readonly List<CommandDef> _defs = new();
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);

    /// <summary>Registers a definition. Returns false when the id is already taken (the first registration wins).</summary>
    public bool Register(CommandDef def)
    {
        if (string.IsNullOrWhiteSpace(def.Id) || !_ids.Add(def.Id)) return false;
        _defs.Add(def);
        return true;
    }

    public CommandDef? Find(string id) => _ids.Contains(id) ? _defs.First(d => d.Id == id) : null;

    public bool Contains(string id) => _ids.Contains(id);

    public IReadOnlyList<CommandDef> All => _defs;

    public IReadOnlyList<CommandDef> ForCategory(string category) =>
        _defs.Where(d => d.Category == category).ToList();
}
