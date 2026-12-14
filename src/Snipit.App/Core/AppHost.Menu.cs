using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;
using WinForms = System.Windows.Forms;
namespace Snipit;

/// <summary>AppHost — menu part. Split from AppHost.cs; a pure move, no behavior change.</summary>
internal sealed partial class AppHost
{
    private WinForms.ContextMenuStrip BuildMenu()
    {
        var m = new WinForms.ContextMenuStrip();
        bool HighContrast() => _prefs.HighContrastHighlight || System.Windows.SystemParameters.HighContrast;
        m.Opening += (_, _) =>
        {
            RefillMenu(m);
            RebuildHistory();
            TrayMenuTheme.Apply(m, HighContrast());   // the history submenu is rebuilt above; recolour it
        };
        RefillMenu(m);
        TrayMenuTheme.Apply(m, HighContrast());
        return m;
    }

    /// <summary>
    /// Rebuilds every item from the command registry, so the menu holds no state of its
    /// own: titles, enablement and check marks are read from the commands at open time.
    /// </summary>
    private void RefillMenu(WinForms.ContextMenuStrip m)
    {
        m.Items.Clear();
        bool first = true;
        foreach (string category in _commands.Categories)
        {
            // The tray menu is decoupled from the panel: it keeps only the quick actions (the
            // overlay shows the rest), so the long menu that hid the common ones is gone.
            var rows = _commands.Rows(category)
                .Where(r => TrayOverlayLayout.StaysInTrayMenu(r.Def.Id) && !TrayOverlayLayout.IsMenuFooter(r.Def.Id))
                .ToList();
            if (rows.Count == 0) continue;
            if (!first) m.Items.Add(new WinForms.ToolStripSeparator());
            first = false;
            m.Items.Add(TrayMenuTheme.Header(category));
            foreach (var (def, enabled, _, checkedOn, title) in rows)
            {
                if (def.Id == CommandIds.CapturePrintScreen) continue;   // the hotkey's behaviour, not a menu row
                if (def.Id == CommandIds.LibraryRecent)
                {
                    _historyItem = new WinForms.ToolStripMenuItem(title) { ToolTipText = def.Description };
                    m.Items.Add(_historyItem);
                    continue;
                }
                var item = new WinForms.ToolStripMenuItem(title)
                {
                    ToolTipText = def.Description,
                    Enabled = enabled,
                    Checked = checkedOn,
                };
                item.Click += (_, _) => _commands.Run(def.Id);
                m.Items.Add(item);
            }
        }

        // The footer: Exit, below a separator, so it is the last row of the menu whatever the
        // categories hold and is never buried among the settings entries.
        foreach (string id in TrayOverlayLayout.MenuFooter)
        {
            if (_commands.Row(id) is not { } row) continue;
            m.Items.Add(new WinForms.ToolStripSeparator());
            var item = new WinForms.ToolStripMenuItem(row.Title) { ToolTipText = row.Def.Description, Enabled = row.Enabled };
            item.Click += (_, _) => _commands.Run(row.Def.Id);
            m.Items.Add(item);
        }
    }

    /// <summary>The command catalog for this host: one entry per user-facing action, ids from CommandIds.</summary>
    private void RegisterCommands()
    {
        const string cap = "Capture", rec = "Record", lib = "Library", app = "App";

        _commands.Register(new CommandDef(CommandIds.ShowLauncher, "Show capture launcher", cap,
            "Open the capture launcher at the top of the screen."), ShowCaptureLauncher);
        _commands.Register(new CommandDef(CommandIds.CaptureToolbox, "Capture…", cap,
            "Open the capture toolbox."), CaptureSessionAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureMenu, CaptureLauncherWindow.MenuCaptureLabel, cap,
            "Select an area. Open the menu during the countdown."), CaptureMenuAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureQuickModeToggle, "Quick Mode", cap,
            "Print Screen immediately captures the full-screen target set in Settings and copies and saves the image."),
            ToggleQuickMode, isToggle: true, isChecked: () => _prefs.QuickMode);
        _commands.Register(new CommandDef(CommandIds.CaptureText, "Copy text from screen…", cap,
            "Drag a box around on-screen text: Snipit reads it with the built-in OCR and opens it for selecting and copying."), CaptureTextAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureScrolling, "Scrolling capture…", cap,
            "Pick a scrollable element and capture its full content as one tall image."), CaptureScrollingAsync);
        _commands.Register(new CommandDef(CommandIds.ScheduleStill, "Schedule still capture", cap,
            "Save one screenshot of a chosen monitor after a delay. Close the schedule window to cancel."),
            () => DispatchCaptureAction(ShowScheduledStill));
        _commands.Register(new CommandDef(CommandIds.MeasureArea, "Measure area", cap,
            "Measure a screen rectangle in pixels without taking a screenshot."), MeasureAreaAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureColor, "Pick colour…", cap,
            "Pick any pixel on screen: shows its colour in a magnifier and copies it as HEX, RGB, HTML, C++ or Delphi text (1-5 or Tab changes the format)."), CaptureColorAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureFullScreen, "Full screen now", cap,
            "Capture the configured monitor, then copy and save the image."), CaptureFullScreenAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureAllScreens, "Capture all screens", cap,
            "Capture all connected monitors, then copy and save the image."), CaptureAllScreensAsync);
        _commands.Register(new CommandDef(CommandIds.CaptureRepeatLast, "Repeat last capture", cap,
            "Capture the same screen rectangle as the previous capture."), CaptureRepeatLastAsync);
        _commands.Register(new CommandDef(CommandIds.CapturePresetRegion, "Capture preset region", cap,
            "Capture the preset region set in Settings."), CapturePresetAsync);
        _commands.Register(new CommandDef(CommandIds.CapturePrintScreen, "Print Screen", cap,
            "The Print Screen hotkey: cancel the open session, capture instantly in Quick Mode, or open the toolbox."), RunPrintScreenCommand);

        _commands.Register(new CommandDef(CommandIds.RecordScreen, "Record screen…", rec,
            "Record a monitor (or the last capture region) to an MP4 video."), ShowRecorder);
        _commands.Register(new CommandDef(CommandIds.RecordIntervalToggle, "Start interval capture", rec,
            "Capture the configured monitor every N seconds into a new folder. Click again to stop."),
            ToggleIntervalCommandAsync, title: () => _interval is not null ? "Stop interval capture" : "Start interval capture");
        _commands.Register(new CommandDef(CommandIds.RecordStop, "Stop recording", rec,
            "Finish the current recording and save the MP4."),
            StopRecordingCommandAsync, enabled: () => _recorder is not null || _videoBridge?.RunningOrStarting is not null);
        _commands.Register(new CommandDef(CommandIds.RecordExport, "Export with FFmpeg…", rec,
            "Convert a recording or GIF to WebM, AV1, MKV, a palette GIF or audio-only, using the bundled FFmpeg."),
            () => ShowExport(lastRecording: null));

        _commands.Register(new CommandDef(CommandIds.LibraryRecent, "Recent captures", lib,
            "Reopen a recent capture in the viewer (recordings play in your default player)."),
            () => { });
        _commands.Register(new CommandDef(CommandIds.LibraryBrowse, "Find captures.", lib,
            "Browse and search captures, recordings, and your tags."), ShowCaptureLibrary);
        _commands.Register(new CommandDef(CommandIds.LibraryNewWhiteboard, "New whiteboard", lib,
            "Open a blank image for drawing. Does not take a screenshot."), () => DispatchCaptureAction(OpenWhiteboard));
        _commands.Register(new CommandDef(CommandIds.LibraryOpenImage, "Open image…", lib,
            "Choose an image to open in the editor."), () => DispatchCaptureAction(OpenImage));
        _commands.Register(new CommandDef(CommandIds.LibraryOpenOutput, "Open output folder", lib,
            "Open the folder where captures are saved."), () => OpenFolder(Exporter.OutputFolder(_prefs)));
        _commands.Register(new CommandDef(CommandIds.LibraryOpenLog, "Open log folder", lib,
            "Logs stay on this computer."), () => OpenFolder(AppPaths.LogDir));
        _commands.Register(new CommandDef(CommandIds.LibraryImagesPdf, "Combine images into a PDF…", lib,
            "Choose several images and combine them into one PDF document in the output folder."), CombineImagesToPdf);

        _commands.Register(new CommandDef(CommandIds.AppSettings, "Settings…", app,
            "Output folder, capture delay, full-screen target and more."), ShowSettings);
        _commands.Register(new CommandDef(CommandIds.AppHideTray, "Hide tray icon", app,
            "Hide the tray icon. Run Snipit again (for example from the Start menu) to bring it back."), HideTrayIcon);
        _commands.Register(new CommandDef(CommandIds.AppPrintScreenBack, "Give Print Screen back", app,
            "Hand the Print Screen key back to Windows now (Snipping Tool). Snipit takes it again the next time it starts."), GivePrintScreenBack);
        _commands.Register(new CommandDef(CommandIds.AppExit, "Exit", app,
            "Quit Snipit. Print Screen goes back to what it did before."),
            ExitFromTrayAsync);
    }

    private void ToggleQuickMode()
    {
        _prefs.QuickMode = !_prefs.QuickMode;
        SavePrefs();
    }

    /// <summary>
    /// The tray panel: a single left-click on the tray icon opens the card grid of commands.
    /// It is independent of the capture overlay (it owns no hook, no picker and no overlay),
    /// and it is excluded from captures, so a capture started from it never includes it.
    /// </summary>
    private void ShowTrayOverlay()
    {
        if (_trayOverlay is not null) { _trayOverlay.Close(); return; }   // the click toggles
        // One row lookup per tile: enablement, check state and title are read from the same
        // command catalog the tray menu uses, so the two surfaces can never disagree.
        (bool Enabled, bool Checked, string Title) Row(string id)
        {
            var def = _commands.Registry.Find(id);
            if (def is null) return (false, false, id);
            var row = _commands.Rows(def.Category).FirstOrDefault(r => r.Def.Id == id);
            if (row.Def is null) return (false, false, def.Title);
            return (row.Enabled, row.IsToggle && row.Checked, row.Title);
        }
        var overlay = new TrayOverlayWindow(
            id => Row(id).Enabled,
            id => Row(id).Checked,
            id => Row(id).Title,
            id => _commands.Run(id),
            ShowTrayMenu,
            () => _prefs.QuickMode,
            () => _commands.Run(CommandIds.CaptureQuickModeToggle));
        _trayOverlay = overlay;
        overlay.Closed += (_, _) => { if (ReferenceEquals(_trayOverlay, overlay)) _trayOverlay = null; };
        overlay.Show();
        overlay.Activate();
    }

    /// <summary>Shows the compact tray menu (the quick actions and Recent captures) at the pointer.</summary>
    private void ShowTrayMenu()
    {
        if (_tray.ContextMenuStrip is not { } menu) return;
        RefillMenu(menu);
        RebuildHistory();
        TrayMenuTheme.Apply(menu, _prefs.HighContrastHighlight || System.Windows.SystemParameters.HighContrast);
        menu.Show(WinForms.Control.MousePosition);
    }

}
