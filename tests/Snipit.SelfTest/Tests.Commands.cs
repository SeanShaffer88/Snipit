using Snipit.Core;

namespace Snipit.SelfTest;

// Command registry, diagnostic events and failure model checks. Each file is one area; Program.cs runs them in order.
static partial class Tests
{
    internal static void Commands()
    {
        Tests.Area("Command registry");
        var reg = new CommandRegistry();
        Check(reg.Register(new CommandDef("a.one", "One", "Cat")), "first registration wins");
        Check(!reg.Register(new CommandDef("a.one", "One again", "Other")), "duplicate id is refused");
        Check(reg.Contains("a.one") && reg.Find("a.one") is CommandDef { Category: "Cat" }, "lookup by id");
        Check(reg.Find("missing") is null && !reg.Contains("missing"), "unknown id is null, not a throw");
        Check(!reg.Register(new CommandDef("", "Blank", "Cat")), "blank id is refused");
        Check(reg.Register(new CommandDef("b.two", "Two", "Cat")) && reg.Register(new CommandDef("c.three", "Three", "Zed")),
              "second and third ids register");
        Check(reg.All.Select(d => d.Id).SequenceEqual(["a.one", "b.two", "c.three"]), "insertion order is preserved");
        Check(reg.ForCategory("Cat").Select(d => d.Id).SequenceEqual(["a.one", "b.two"]) && reg.ForCategory("Zed").Count == 1,
              "category filter");
        Check(reg.ForCategory("Nope").Count == 0, "empty category is empty");

        Tests.Area("CommandIds catalog");
        var ids = new[]
        {
            CommandIds.ShowLauncher, CommandIds.CaptureOpen, CommandIds.CaptureToolbox, CommandIds.CaptureRegion, CommandIds.CaptureWindow, CommandIds.CaptureMenu, CommandIds.CaptureQuickModeToggle, CommandIds.CaptureText,
            CommandIds.CaptureScrolling, CommandIds.CaptureColor, CommandIds.MeasureArea, CommandIds.ScheduleStill, CommandIds.CaptureFullScreen, CommandIds.CaptureAllScreens,
            CommandIds.CaptureRepeatLast, CommandIds.CapturePresetRegion, CommandIds.CapturePrintScreen,
            CommandIds.RecordScreen, CommandIds.RecordAudioOptions, CommandIds.RecordIntervalToggle, CommandIds.RecordStop, CommandIds.RecordExport,
            CommandIds.LibraryRecent, CommandIds.LibraryOpenImage, CommandIds.LibraryOpenOutput, CommandIds.LibraryOpenLog,
            CommandIds.LibraryImagesPdf, CommandIds.LibraryBrowse, CommandIds.LibraryNewWhiteboard,
            CommandIds.AppSettings, CommandIds.AppHideTray, CommandIds.AppPrintScreenBack, CommandIds.AppExit,
        };
        Check(ids.Distinct().Count() == ids.Length, $"all {ids.Length} command ids are unique");
        Check(ids.All(id => id.Contains('.')), "ids are namespaced");

        Tests.Area("TrayOverlayLayout");
        {
            var tiles = TrayOverlayLayout.Tiles;
            Check(tiles.Select(t => t.Id).Distinct().Count() == tiles.Count, "overlay: no command gets two tiles");
            Check(tiles.All(t => ids.Contains(t.Id)), "overlay: every tile is a registered command");
            Check(tiles.Select(t => t.Glyph).Distinct().Count() == tiles.Count, "overlay: every tile has its own glyph");
            Check(TrayOverlayLayout.Sections().SequenceEqual(new[] { "Capture", "Record", "Library", "App" }),
                  "overlay: cards are Capture, Record, Library, App");
            // TileWidth is 96 with 4 px padding; at 11 px the longest label that fits without
            // trimming is 14 characters ("Output folder" is the longest real one).
            Check(tiles.All(t => t.Label.Length is > 0 and <= 14), "overlay: labels fit a tile");
            Check(tiles.All(t => t.Description.Length > t.Label.Length), "overlay: every tile explains itself beyond its label");
            Check(TrayOverlayLayout.Section("Capture").Count == 8 && TrayOverlayLayout.Section("App").Count == 3,
                  "overlay: every action is on a card");

            // The two surfaces are decoupled: the overlay carries the long tail, the menu the short one.
            Check(TrayOverlayLayout.QuickTiles().Select(t => t.Id).SequenceEqual(new[]
                  {
                      CommandIds.CaptureOpen, CommandIds.CaptureAllScreens, CommandIds.CaptureScrolling, CommandIds.RecordScreen, CommandIds.AppSettings,
                  }), "menu: only the quick actions stay there");
            Check(ids.Where(id => TrayOverlayLayout.StaysInTrayMenu(id)).All(id =>
                      TrayOverlayLayout.HasTile(id) || id is CommandIds.ShowLauncher or CommandIds.CapturePrintScreen
                         or CommandIds.CaptureQuickModeToggle or CommandIds.LibraryRecent or CommandIds.RecordStop
                         or CommandIds.MeasureArea or CommandIds.ScheduleStill or CommandIds.LibraryNewWhiteboard or CommandIds.AppExit),
                  "menu: what stays is the quick set plus the nine menu-only entries");
            Check(ids.Where(id => TrayOverlayLayout.StaysInTrayMenu(id)).Count() == 14,
                  "menu: fourteen quick and menu-only rows");

            // Exit is the menu's own last row: reachable with the tray alone, and not a panel tile.
            Check(!TrayOverlayLayout.HasTile(CommandIds.AppExit), "overlay: Exit is not a tile");
            Check(TrayOverlayLayout.StaysInTrayMenu(CommandIds.AppExit), "menu: Exit stays in the tray menu");
            Check(TrayOverlayLayout.MenuFooter.SequenceEqual(new[] { CommandIds.AppExit }),
                  "menu: Exit is the footer row, drawn last");
            Check(TrayOverlayLayout.IsMenuFooter(CommandIds.AppExit) && !TrayOverlayLayout.IsMenuFooter(CommandIds.AppSettings),
                  "menu: only the footer commands are lifted out of their category");
            Check(TrayOverlayLayout.QuickTiles().All(t => !TrayOverlayLayout.IsMenuFooter(t.Id)),
                  "menu: the footer is not part of the quick set (no duplicate rows)");
            Check(TrayOverlayLayout.Tiles.All(t => t.Section != "App" || t.Id != CommandIds.AppExit),
                  "overlay: the App card has no Exit tile to duplicate");
            Check(!TrayOverlayLayout.HasTile(CommandIds.ShowLauncher) && !TrayOverlayLayout.HasTile(CommandIds.CapturePrintScreen),
                  "overlay: the panel opener and the hotkey are not tiles");
            Check(!TrayOverlayLayout.HasTile(CommandIds.CaptureMenu) && !TrayOverlayLayout.StaysInTrayMenu(CommandIds.CaptureMenu),
                  "menu capture stays in the launcher without adding a tray action");
            Check(TrayOverlayLayout.Tiles.Count(t => t.Quick) == 5, "overlay: five tiles are also in the menu");
            // Geometry: a tile's footprint includes its margin, the card includes its padding and
            // border. Getting any of these wrong is what made the shipped panel report one more
            // column than it could draw and size the body shorter than the cards.
            Check(TrayOverlayLayout.Columns(TrayOverlayLayout.CardWidthFor(3)) == 3
                  && TrayOverlayLayout.Columns(TrayOverlayLayout.CardWidthFor(4)) == 4,
                  "overlay: a card fits exactly the columns it was built for");
            Check(TrayOverlayLayout.Columns(0) == 1, "overlay: a narrow card still fits one tile");
            double tileSlot = TrayOverlayLayout.TileWidth + 2 * TrayOverlayLayout.TileMargin;
            Check(TrayOverlayLayout.Columns(2 * tileSlot + 2 * TrayOverlayLayout.CardPadding + 2) == 2,
                  "overlay: the tile margin counts toward the width");

            // A card's height covers its tile rows at the real row step (tile + margins).
            double cardW = TrayOverlayLayout.CardWidthFor(4);
            double cardBase = TrayOverlayLayout.CardBorder + TrayOverlayLayout.CardTitle + 2 * TrayOverlayLayout.CardPadding;
            Check(Math.Abs(TrayOverlayLayout.CardSize(8, cardW).Height - (cardBase + 2 * TrayOverlayLayout.TileStepY)) < 0.001,
                  "overlay: eight tiles at four columns make a two-row card");
            Check(Math.Abs(TrayOverlayLayout.CardSize(4, cardW).Height - (cardBase + TrayOverlayLayout.TileStepY)) < 0.001,
                  "overlay: four tiles at four columns make one row");

            // The panel is one column of cards: its height is the sum of the cards, never a
            // "row of cards" height that the stack then overflows.
            double sum = TrayOverlayLayout.Sections().Sum(sec => TrayOverlayLayout.CardSize(TrayOverlayLayout.Section(sec).Count, cardW).Height)
                         + (TrayOverlayLayout.Sections().Count - 1) * TrayOverlayLayout.CardGap;
            Check(Math.Abs(TrayOverlayLayout.PanelHeight(cardW) - sum) < 0.001,
                  "overlay: panel height is every card stacked, plus the gaps");
            Check(TrayOverlayLayout.PanelHeight(cardW) > 4 * TrayOverlayLayout.TileHeight,
                  "overlay: the panel is taller than one card (cards stack vertically)");
            Check(Math.Abs(TrayOverlayLayout.PanelWidth(cardW)
                           - (cardW + 2 * (TrayOverlayLayout.Gap + 2) + TrayOverlayLayout.CardBorder)) < 0.001,
                  "overlay: the panel is only slightly wider than its one card column");

            // The whole panel must fit above the taskbar on a 768-px screen (the smallest
            // common laptop) without a scrollbar: 768 − 40 taskbar − 58 window chrome − 16 margins.
            Check(TrayOverlayLayout.PanelHeight(cardW) <= 768 - 40 - 58 - 16,
                  "overlay: every card fits on a 1366x768 screen without scrolling");
            Check(TrayOverlayLayout.PanelWidth(cardW) <= 480,
                  "overlay: the panel is a narrow column, not a wide grid");
            Check(TrayOverlayLayout.CardWidthFor(4) > TrayOverlayLayout.CardWidthFor(3),
                  "overlay: four tiles across need a wider card than three");
        }

        Tests.Area("Radial launcher and command palette");
        Check(LauncherActions.Palette.All(entry => ids.Contains(entry.Id)), "palette: every entry is a registered command");
        Check(LauncherActions.Palette.Select(entry => entry.Id).Distinct().Count() == LauncherActions.Palette.Count,
            "palette: command ids are not duplicated");
        Check(LauncherActions.Palette.Take(7).SequenceEqual(LauncherActions.Primary)
            && LauncherActions.Primary.Select(a => a.Shortcut).SequenceEqual(Enumerable.Range(1, 7).Select(i => (int?)i)),
            "palette: primary actions have unique window-local shortcuts");
        Check(LauncherActions.Primary[0].Id == CommandIds.CaptureOpen && LauncherActions.Center.Id == CommandIds.CaptureToolbox
            && LauncherActions.Wedges.Select(a => a.Id).SequenceEqual(new[] { CommandIds.RecordScreen, CommandIds.CaptureFullScreen,
                CommandIds.CaptureText, CommandIds.CaptureWindow, CommandIds.CaptureRegion }),
            "radial: center toolbox and five purposeful wedges");
        Check(RadialLayout.Tools.All(a => ids.Contains(a.Id)) && RadialLayout.Tools.Select(a => a.Id).Distinct().Count() == RadialLayout.Tools.Count
            && RadialLayout.Tools.All(a => a.Id != CommandIds.CaptureOpen && a.Id != CommandIds.ShowLauncher && a.Id != CommandIds.AppSettings),
            "radial: configurable choices are existing unique commands and never reopen the launcher or displace Settings");
        Check(RadialLayout.DefaultIds().SequenceEqual(new[] { CommandIds.CaptureToolbox, CommandIds.RecordScreen,
            CommandIds.CaptureFullScreen, CommandIds.CaptureText, CommandIds.CaptureWindow, CommandIds.CaptureRegion })
            && RadialLayout.Actions(null)[3].Label == "Text Capture",
            "radial: default center and clockwise positions put Text Capture in the former Audio slot");
        var assigned = RadialLayout.Assign(RadialLayout.DefaultIds(), 0, CommandIds.CaptureText);
        Check(assigned[0] == CommandIds.CaptureText && assigned[3] == CommandIds.CaptureToolbox
            && assigned.Distinct().Count() == RadialLayout.SlotCount,
            "radial: assigning an existing tool to center swaps its former sector");
        assigned = RadialLayout.Assign(assigned, 3, CommandIds.RecordAudioOptions);
        Check(assigned[3] == CommandIds.RecordAudioOptions && assigned[0] == CommandIds.CaptureText
            && RadialLayout.Actions(assigned)[3].Help.Contains("Does not start recording", StringComparison.Ordinal),
            "radial: Audio remains opt-in and opens only existing recording options");
        var repaired = RadialLayout.Sanitize(new[] { CommandIds.CaptureText, "unknown", CommandIds.CaptureText,
            CommandIds.RecordAudioOptions, CommandIds.AppExit, "" });
        Check(repaired[0] == CommandIds.CaptureText && repaired[3] == CommandIds.RecordAudioOptions
            && repaired.Length == RadialLayout.SlotCount && repaired.Distinct().Count() == RadialLayout.SlotCount
            && repaired.All(id => RadialLayout.Tools.Any(action => action.Id == id)),
            "radial: corrupt and duplicate assignments repair without moving valid intentional slots");
        Check(RadialLayout.Sanitize(null).SequenceEqual(RadialLayout.DefaultIds())
            && RadialLayout.Sanitize(Array.Empty<string>()).SequenceEqual(RadialLayout.DefaultIds()),
            "radial: missing and empty layouts use the new default");
        var oldOrder = RadialLayout.Assign(RadialLayout.DefaultIds(), 2, CommandIds.CaptureColor);
        for (int outerCount = 5; outerCount <= 7; outerCount++)
        {
            var expanded = RadialLayout.Sanitize(oldOrder, outerCount);
            Check(expanded.Length == outerCount + 1 && expanded.Take(6).SequenceEqual(oldOrder)
                && expanded.Distinct().Count() == outerCount + 1 && RadialLayout.PositionsFor(outerCount).Count == outerCount + 1,
                $"radial {outerCount}: expansion is unique, ordered, and preserves existing action IDs");
            Check(RadialLayout.Sanitize(expanded, 5).SequenceEqual(oldOrder),
                $"radial {outerCount}: reduction preserves the original first six positions");
            var rotated = RadialLayout.Assign(expanded, outerCount, expanded[0], outerCount);
            Check(rotated[0] == expanded[outerCount] && rotated[outerCount] == expanded[0] && rotated.Distinct().Count() == outerCount + 1,
                $"radial {outerCount}: assigning center to last wedge swaps unique IDs");
            var repairedExpanded = RadialLayout.Sanitize(new[] { CommandIds.CaptureText, "", CommandIds.AppExit,
                CommandIds.CaptureText, "", "", CommandIds.CaptureMenu, "" }, outerCount);
            Check(repairedExpanded[0] == CommandIds.CaptureText && repairedExpanded.Distinct().Count() == outerCount + 1
                && repairedExpanded.All(id => RadialLayout.Tools.Any(a => a.Id == id)),
                $"radial {outerCount}: malformed mixed settings repair only allowed actions");
            var m = RadialMetrics.For(outerCount);
            // The icon and two-line label occupy a conservative 52-DIP-high box.
            // Its four corners always stay inside their actual sector and outside the center.
            bool labelFits = true;
            for (int i = 0; i < outerCount; i++)
            {
                double a = RadialLayout.Angle(i, outerCount) * Math.PI / 180;
                foreach (double x in new[] { -m.OuterLabelWidth / 2, m.OuterLabelWidth / 2 })
                foreach (double y in new[] { -26d, 26d })
                {
                    double radial = m.LabelRadius + x * Math.Cos(a) + y * Math.Sin(a);
                    double tangent = -x * Math.Sin(a) + y * Math.Cos(a);
                    double radius = Math.Sqrt(radial * radial + tangent * tangent);
                    labelFits &= radius < m.Outer && radius > m.Inner &&
                        Math.Abs(Math.Atan2(tangent, radial) * 180 / Math.PI) < 180d / outerCount - 0.4;
                }
            }
            Check(labelFits, $"radial {outerCount}: all label bounds fit inside their sectors");
            Check(m.FitsRing(new RectPx(-1920, 0, 1920, 1080), 2) && !m.FitsRing(new RectPx(-400, 0, 400, 260), 2),
                $"radial {outerCount}: adequate DPI work area uses ring, tiny one uses accessible list");
        }
        Check(RadialLayout.OuterCount(99) == 5 && RadialLayout.OuterCount(-1) == 5,
            "radial: invalid outer count cannot silently opt in to expansion");
        foreach (string style in new[] { LauncherActions.Radial, LauncherActions.Bar })
        {
            var origin = new CaptureLauncherOrigin(style, -600, 420);
            Check(origin.CanReturn && origin.X == -600 && origin.Y == 420,
                $"{style}: origin retains the physical pointer anchor");
            Check(CaptureCancelRouting.Picker(origin, false, false, false, false) == PickerCancelRoute.Origin &&
                CaptureCancelRouting.Picker(origin, false, false, true, false) == PickerCancelRoute.Origin,
                $"{style}: Escape from a directly chosen normal or special tool returns to originating launcher");
            Check(CaptureCancelRouting.Picker(origin, true, false, false, false) == PickerCancelRoute.Toolbox &&
                CaptureCancelRouting.Picker(origin, true, true, false, false) == PickerCancelRoute.Origin,
                $"{style}: explicit advanced toolbox remains a separate level, then returns to origin");
            Check(CaptureCancelRouting.Picker(origin, false, false, false, true) == PickerCancelRoute.End &&
                !CaptureCancelRouting.Countdown(origin, true) && CaptureCancelRouting.Countdown(origin, false),
                $"{style}: global/panic cancellation ends; local countdown Escape returns only before capture");
        }
        Check(CaptureCancelRouting.Picker(default, false, false, false, false) == PickerCancelRoute.Toolbox &&
            CaptureCancelRouting.Picker(default, true, true, false, false) == PickerCancelRoute.End &&
            CaptureCancelRouting.Picker(default, false, false, true, false) == PickerCancelRoute.End &&
            !CaptureCancelRouting.Countdown(default, false),
            "direct command cancellation preserves legacy toolbox behavior without inventing a launcher origin");
        Check(LauncherActions.Palette.Any(a => a.Id == CommandIds.CaptureToolbox) && LauncherActions.Center.Id != LauncherActions.Primary[0].Id,
            "palette Capture opens selected launcher, while explicit advanced toolbox and radial center never reopen it");
        Check(TrayOverlayLayout.StaysInTrayMenu(CommandIds.CaptureOpen) && !TrayOverlayLayout.StaysInTrayMenu(CommandIds.CaptureToolbox),
            "right-click Capture routes to selected launcher instead of bypassing it");
        foreach (bool quick in new[] { false, true })
        {
            Check(LauncherActions.PrintScreen(true, false, quick) == PrintScreenActivation.CancelCapture
                && LauncherActions.PrintScreen(true, true, quick) == PrintScreenActivation.CancelCapture,
                "Print Screen cancels an active capture even with another launcher present");
            Check(LauncherActions.PrintScreen(false, true, quick) == PrintScreenActivation.DismissLauncher,
                "second Print Screen dismisses an open launcher regardless of Quick Mode");
        }
        Check(LauncherActions.PrintScreen(false, false, false) == PrintScreenActivation.OpenLauncher,
            "ordinary Print Screen opens the configured launcher, never the old toolbox directly");
        Check(LauncherActions.PrintScreen(false, false, true) == PrintScreenActivation.InstantCapture,
            "Quick Mode Print Screen remains immediate");
        Check(LauncherActions.Palette.Any(a => a.Id == CommandIds.ShowLauncher)
            && LauncherActions.Palette.Any(a => a.Id == CommandIds.CaptureScrolling)
            && LauncherActions.Palette.Any(a => a.Id == CommandIds.AppExit),
            "palette: previous actions are discoverable");
        Check(LauncherActions.Palette.All(a => a.Id != CommandIds.CapturePrintScreen && a.Id != CommandIds.LibraryRecent),
            "palette: no non-executing rows or global hotkey action");
        Check(LauncherActions.Primary[5].Matches("system microphone") && LauncherActions.Primary[3].Matches("FULL SCREEN")
            && !LauncherActions.Primary[0].Matches("microphone"), "command search matches multiword help or label, case insensitive");

        var displayWork = new RectPx(-1600, 120, 1600, 850);
        Check(LauncherPlacement.AtPointer(displayWork, 1.5, -800, 500, 326, 374, 163)
            == new RectPx(-1044, 256, 489, 561), "radial: native pixel anchor at 150% on negative x monitor");
        foreach (double dpi in new[] { 1.0, 1.5, 2.0 })
        {
            foreach (var pt in new[] { (-1600, 120), (-1, 969), (-800, 1000), (-800, 90) })
            {
                var radial = LauncherPlacement.AtPointer(displayWork, dpi, pt.Item1, pt.Item2, 326, 374, 163);
                var palette = LauncherPlacement.BesideTray(displayWork, dpi, pt.Item1, pt.Item2, 344, 322);
                Check(radial.Intersect(displayWork) == radial && palette.Intersect(displayWork) == palette,
                    $"launch surfaces fully clamped at {dpi * 100}% / {pt}");
            }
        }
        var topTray = LauncherPlacement.BesideTray(displayWork, 1, -800, 0, 344, 322);
        var bottomTray = LauncherPlacement.BesideTray(displayWork, 1, -800, 1000, 344, 322);
        Check(topTray.Y == displayWork.Y + 8 && bottomTray.Bottom == displayWork.Bottom - 8,
            "palette opens inside work area for taskbar above or below");
        var smallWork = new RectPx(-200, 0, 200, 210);
        Check(LauncherPlacement.AtPointer(smallWork, 2, -10, 10, 326, 374, 163) == smallWork
            && LauncherPlacement.BesideTray(smallWork, 2, -10, 10, 344, 322) == smallWork,
            "pop-ups cannot exceed a small physical work area");

        Tests.Area("DiagnosticLog");
        var log = new DiagnosticLog();
        var seen = new List<DiagEvent>();
        using (log.Subscribe(seen.Add))
        {
            for (int i = 0; i < 600; i++)
                log.Publish(DiagEvent.Now(DiagLevel.Info, "test", "tick", $"event {i}"));
            Check(seen.Count == 600, "live delivery to a subscriber");
            var tail = log.Snapshot(1_000);
            Check(tail.Count == 512, "tail buffer holds only capacity events");
            Check(tail[0].Message == "event 88" && tail[^1].Message == "event 599", "oldest first, newest kept");
        }
        var after = new List<DiagEvent>();
        using (log.Subscribe(after.Add))
        {
            log.Publish(DiagEvent.Now(DiagLevel.Warn, "test", "warn", "after dispose"));
            Check(after.Count == 1, "a new subscriber receives new events");
        }
        log.Publish(DiagEvent.Now(DiagLevel.Error, "test", "err", "nobody listens"));
        Check(after.Count == 1, "a disposed subscription stops receiving");
        bool observerThrew = false, publishSurvived = false;
        using (log.Subscribe(_ => throw new InvalidOperationException("bad observer")))
        using (log.Subscribe(_ => { observerThrew = true; }))
        {
            log.Publish(DiagEvent.Now(DiagLevel.Info, "test", "boom", "hostile observer"));
            publishSurvived = true;
        }
        Check(observerThrew && publishSurvived, "a throwing observer is contained; the publisher and other observers continue");
        log.Clear();
        Check(log.Snapshot().Count == 0, "clear empties the tail");

        Tests.Area("Failure model");
        var f = Failure.Of("capture", "engine.failed", "The capture failed.", new InvalidOperationException("no source"), "Try again");
        Check(f.Module == "capture" && f.Code == "engine.failed", "failure carries module and code");
        Check(f.Detail == "no source", "detail carries the underlying cause message");
        Check(f.ToString() == "[capture/engine.failed] The capture failed. (Try again)", "actionable single-line format");
        var bare = Failure.Of("library", "io.failed", "Could not read the folder.");
        Check(bare.Detail is null && bare.Hint is null && bare.ToString().Contains("[library/io.failed]", StringComparison.Ordinal),
              "a failure without cause or hint still formats");

        Tests.Area("AppStateMachine snapshots");
        var sm = new AppStateMachine();
        var states = new List<AppState>();
        sm.StateChanged += states.Add;
        Check(sm.TryTransition(AppState.ModeMenu) && sm.TryTransition(AppState.RegionPicking) && sm.TryTransition(AppState.Captured),
              "menu -> region -> captured accepted");
        Check(!sm.TryTransition(AppState.FullScreenInstant), "captured -> fullscreen is not a legal jump");
        Check(sm.State == AppState.Captured, "state unchanged after a refused transition");
        Check(states.SequenceEqual([AppState.ModeMenu, AppState.RegionPicking, AppState.Captured]), "StateChanged fires once per accepted transition");
        var hist = sm.RecentTransitions();
        Check(hist.Count == 3 && hist[0] is { From: AppState.Idle, To: AppState.ModeMenu } && hist[2].To == AppState.Captured,
              "history is oldest first with from/to");
        Check(sm.Describe().StartsWith("state=Captured; transitions=ModeMenu -> RegionPicking -> Captured", StringComparison.Ordinal),
              "Describe is a one-line snapshot");
        sm.ForceIdle();
        Check(sm.State == AppState.Idle && states[^1] == AppState.Idle, "ForceIdle records and raises");
        var count = states.Count;
        sm.ForceIdle();
        Check(states.Count == count, "ForceIdle on Idle is a no-op");
        Check(sm.RecentTransitions(1).Count == 1, "RecentTransitions honours max");
    }
}
