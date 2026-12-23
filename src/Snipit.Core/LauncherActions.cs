namespace Snipit.Core;

/// <summary>A launcher entry with a stable command id, UI label, icon and optional window-local shortcut.</summary>
public sealed record LauncherAction(string Id, string Label, string Glyph, string Help, int? Shortcut = null)
{
    public bool Matches(string query) =>
        string.IsNullOrWhiteSpace(query) || query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(term => (Label + " " + Help).Contains(term, StringComparison.OrdinalIgnoreCase));
}

/// <summary>One ordered command set for the pointer launcher and the tray command palette.</summary>
public static class LauncherActions
{
    public static IReadOnlyList<LauncherAction> Primary { get; } = Array.AsReadOnly(new LauncherAction[]
    {
        new(CommandIds.CaptureOpen, "Capture", "\uE722", "Open the capture launcher selected in Settings.", 1),
        new(CommandIds.RecordScreen, "Record", "\uE7C8", "Open the screen recording controls; nothing records until you start.", 2),
        new(CommandIds.CaptureRegion, "Region", "\uE7C4", "Drag a rectangle to capture a region.", 3),
        new(CommandIds.CaptureFullScreen, "Full screen", "\uE7F4", "Capture your configured full-screen target.", 4),
        new(CommandIds.CaptureWindow, "Window", "\uE8A7", "Point at a window and click to capture it.", 5),
        new(CommandIds.RecordAudioOptions, "Audio options", "\uE720", "Configure system sound or microphone in the recorder. Does not start recording.", 6),
        new(CommandIds.AppSettings, "Settings", "\uE713", "Open Snipit preferences.", 7),
    });

    // Unlike the palette entry, a launcher center must proceed to capture modes, never reopen itself.
    public static LauncherAction Center { get; } = new(CommandIds.CaptureToolbox, "Capture", "\uE722",
        "Open advanced capture modes, including Element, Freehand and delay.");

    // Clockwise from top: Record, Full Screen, Audio options, Window, Region.
    public static IReadOnlyList<LauncherAction> Wedges { get; } = Array.AsReadOnly(
        new[] { Primary[1], Primary[3], Primary[5], Primary[4], Primary[2] });

    public static IReadOnlyList<LauncherAction> Palette { get; } = Array.AsReadOnly(Primary.Concat(new LauncherAction[]
    {
        new(CommandIds.CaptureToolbox, "Advanced capture toolbox", "\uE8A7", "Open additional capture modes, including Element, Freehand and delay."),
        new(CommandIds.ShowLauncher, "Show capture launcher", "\uE8A5", "Open the radial menu at the pointer or the classic top capture bar, as configured."),
        new(CommandIds.CaptureMenu, "Capture a menu", "\uE700", "Select an area; open the menu during the countdown."),
        new(CommandIds.CaptureQuickModeToggle, "Quick Mode", "\uE945", "Toggle instant Print Screen captures."),
        new(CommandIds.CaptureText, "Copy text from screen", "\uE8D2", "Read and copy screen text with OCR."),
        new(CommandIds.CaptureScrolling, "Scrolling capture", "\uE74A", "Capture a scrollable element as one tall image."),
        new(CommandIds.ScheduleStill, "Schedule still capture", "\uE823", "Schedule a screenshot after a delay."),
        new(CommandIds.MeasureArea, "Measure area", "\uE739", "Measure a screen rectangle in pixels."),
        new(CommandIds.CaptureColor, "Pick colour", "\uE790", "Copy a pixel's colour code."),
        new(CommandIds.CaptureAllScreens, "All screens", "\uE7F8", "Capture every monitor as one image."),
        new(CommandIds.CaptureRepeatLast, "Repeat last capture", "\uE72C", "Capture the same screen rectangle as before."),
        new(CommandIds.CapturePresetRegion, "Preset region", "\uE7C4", "Capture the saved preset rectangle."),
        new(CommandIds.RecordIntervalToggle, "Interval capture", "\uE916", "Start or stop periodic captures."),
        new(CommandIds.RecordStop, "Stop recording", "\uE71A", "Finish the current recording."),
        new(CommandIds.RecordExport, "Convert recording", "\uE8B5", "Export a recording or GIF using FFmpeg."),
        new(CommandIds.LibraryBrowse, "Find captures", "\uE721", "Browse and search captures and tags, including recent captures."),
        new(CommandIds.LibraryOpenImage, "Open image", "\uE8B7", "Open an image in the editor."),
        new(CommandIds.LibraryNewWhiteboard, "New whiteboard", "\uE70F", "Open a blank image for drawing."),
        new(CommandIds.LibraryOpenOutput, "Open output folder", "\uE838", "Open the saved captures folder."),
        new(CommandIds.LibraryOpenLog, "Open log folder", "\uE9D9", "Open local logs."),
        new(CommandIds.LibraryImagesPdf, "Make a PDF", "\uE8A5", "Combine several images into a PDF."),
        new(CommandIds.AppPrintScreenBack, "Give Print Screen back", "\uE76D", "Return the global Print Screen shortcut to Windows."),
        new(CommandIds.AppHideTray, "Hide tray icon", "\uE890", "Hide the icon until Snipit is next opened."),
        new(CommandIds.AppExit, "Exit", "\uE8BB", "Quit Snipit."),
    }).ToArray());

    public const string Radial = "Radial";
    public const string Bar = "Bar";
    public static string SanitizeStyle(string? value) => value == Bar ? Bar : Radial;

    // Busy capture takes precedence; a second press dismisses the launcher regardless of Quick Mode.
    public static PrintScreenActivation PrintScreen(bool captureBusy, bool launcherVisible, bool quickMode) =>
        captureBusy ? PrintScreenActivation.CancelCapture : launcherVisible ? PrintScreenActivation.DismissLauncher
            : quickMode ? PrintScreenActivation.InstantCapture : PrintScreenActivation.OpenLauncher;
}

public enum PrintScreenActivation { CancelCapture, DismissLauncher, InstantCapture, OpenLauncher }

/// <summary>Physical-pixel placement shared by both pop-ups. Anchor and work area use one coordinate system.</summary>
public static class LauncherPlacement
{
    public static RectPx AtPointer(RectPx work, double scale, int x, int y, double widthDip, double heightDip, double anchorYDip)
    {
        var size = Size(work, scale, widthDip, heightDip);
        // The radial control, not the settings pill below it, is centered on the pointer.
        int anchorY = (int)Math.Round(anchorYDip / heightDip * size.Height);
        return Clamp(work, size, x - size.Width / 2, y - anchorY);
    }

    public static RectPx BesideTray(RectPx work, double scale, int x, int y, double widthDip, double heightDip)
    {
        var size = Size(work, scale, widthDip, heightDip);
        int gap = (int)Math.Max(1, Math.Round(8 * scale));
        // If the taskbar sits on top/left/right instead of bottom, grow into the work area.
        int left = x <= work.X ? work.X + gap : x >= work.Right ? work.Right - size.Width - gap : x - size.Width / 2;
        int top = y < work.Y ? work.Y + gap
            : y >= work.Bottom ? work.Bottom - size.Height - gap
            : y < work.Y + work.Height / 2 ? y + gap : y - size.Height - gap;
        return Clamp(work, size, left, top);
    }

    private static RectPx Size(RectPx work, double scale, double widthDip, double heightDip) =>
        new(0, 0,
            Math.Clamp((int)Math.Round(widthDip * scale), 1, Math.Max(1, work.Width)),
            Math.Clamp((int)Math.Round(heightDip * scale), 1, Math.Max(1, work.Height)));

    private static RectPx Clamp(RectPx work, RectPx size, int left, int top) =>
        new(Math.Clamp(left, work.X, Math.Max(work.X, work.Right - size.Width)),
            Math.Clamp(top, work.Y, Math.Max(work.Y, work.Bottom - size.Height)), size.Width, size.Height);
}
