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
            CommandIds.ShowLauncher, CommandIds.CaptureToolbox, CommandIds.CaptureQuickModeToggle, CommandIds.CaptureText,
            CommandIds.CaptureScrolling, CommandIds.CaptureColor, CommandIds.CaptureFullScreen, CommandIds.CaptureAllScreens,
            CommandIds.CaptureRepeatLast, CommandIds.CapturePresetRegion, CommandIds.CapturePrintScreen,
            CommandIds.RecordScreen, CommandIds.RecordIntervalToggle, CommandIds.RecordStop, CommandIds.RecordExport,
            CommandIds.LibraryRecent, CommandIds.LibraryOpenImage, CommandIds.LibraryOpenOutput, CommandIds.LibraryOpenLog,
            CommandIds.LibraryImagesPdf,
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
            Check(TrayOverlayLayout.Section("Capture").Count == 8 && TrayOverlayLayout.Section("App").Count == 4,
                  "overlay: every action is on a card");

            // The two surfaces are decoupled: the overlay carries the long tail, the menu the short one.
            Check(TrayOverlayLayout.QuickTiles().Select(t => t.Id).SequenceEqual(new[]
                  {
                      CommandIds.CaptureToolbox, CommandIds.CaptureAllScreens, CommandIds.RecordScreen, CommandIds.AppSettings,
                  }), "menu: only the quick actions stay there");
            Check(ids.Where(id => TrayOverlayLayout.StaysInTrayMenu(id)).All(id =>
                      TrayOverlayLayout.HasTile(id) || id is CommandIds.ShowLauncher or CommandIds.CapturePrintScreen
                         or CommandIds.CaptureQuickModeToggle or CommandIds.LibraryRecent or CommandIds.RecordStop),
                  "menu: what stays is the quick set plus the five menu-only entries");
            Check(ids.Where(id => TrayOverlayLayout.StaysInTrayMenu(id)).Count() == 9,
                  "menu: nine rows left in the menu");
            Check(!TrayOverlayLayout.HasTile(CommandIds.ShowLauncher) && !TrayOverlayLayout.HasTile(CommandIds.CapturePrintScreen),
                  "overlay: the panel opener and the hotkey are not tiles");
            Check(TrayOverlayLayout.Tiles.Count(t => t.Quick) == 4, "overlay: four tiles are also in the menu");
            Check(TrayOverlayLayout.Columns(3 * TrayOverlayLayout.TileWidth + 2 * TrayOverlayLayout.Gap + 2 * TrayOverlayLayout.CardPadding + 2) == 3,
                  "overlay: a card fits three tiles across");
            Check(TrayOverlayLayout.Columns(0) == 1, "overlay: a narrow card still fits one tile");
            Check(Math.Abs(TrayOverlayLayout.CardSize(8, 320).Height - (TrayOverlayLayout.CardTitle + 4 * TrayOverlayLayout.TileHeight + 3 * TrayOverlayLayout.Gap + 2 * TrayOverlayLayout.CardPadding)) < 0.001,
                  "overlay: eight tiles at two columns make a four-row card");
            Check(TrayOverlayLayout.PanelHeight(320, 2) > TrayOverlayLayout.CardSize(8, 320).Height,
                  "overlay: two card rows make a taller panel");
            Check(Math.Abs(TrayOverlayLayout.CardSize(8, 330).Height - (TrayOverlayLayout.CardTitle + 3 * TrayOverlayLayout.TileHeight + 2 * TrayOverlayLayout.Gap + 2 * TrayOverlayLayout.CardPadding)) < 0.001,
                  "overlay: a wide card is three tile rows tall for eight tiles");
        }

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
