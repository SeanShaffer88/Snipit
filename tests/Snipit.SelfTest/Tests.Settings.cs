using Snipit.Core;

namespace Snipit.SelfTest;

// Settings checks. Each file is one area; Program.cs runs them in order.
static partial class Tests
{
    internal static void Settings()
    {
        Tests.Area("Preferences");
        var p = new Preferences { ImageFormat = "webp", DefaultDelaySeconds = 4, DimmerOpacity = 5, MatteColor = "Pink", FullScreenTarget = "Monitor:3", EditorBounds = new[] { 1, 2 } }.Sanitize();
        Check(p.ImageFormat == "png" && p.DefaultDelaySeconds == 0, "sanitize format/delay");
        Check(p.DimmerOpacity == 0.9 && p.MatteColor == "Transparent" && p.EditorBounds is null, "sanitize opacity/matte/bounds");
        Check(p.FullScreenTarget == "CurrentMonitor", "persisted target is never a specific monitor index");
        Check(new Preferences { MatteColor = "Black" }.MatteArgb == 0xFF000000u && new Preferences().MatteArgb == 0u, "matte argb");

        string dir = Path.Combine(Path.GetTempPath(), "snipit-selftest-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "prefs.json");
        try
        {
            var fresh = PrefsStore.Load(file, out var w0);
            Check(w0 is null && fresh.ImageFormat == "png", "missing file -> defaults, no warning");
            PrefsStore.Save(file, new Preferences { ImageFormat = "jpg", DefaultDelaySeconds = 5, FullScreenTarget = "AllMonitors" });
            var back = PrefsStore.Load(file, out var w1);
            Check(w1 is null && back.ImageFormat == "jpg" && back.DefaultDelaySeconds == 5 && back.FullScreenTarget == "AllMonitors", "save/load round trip");
            PrefsStore.Save(file, new Preferences { ImageFormat = "png" });
            Check(PrefsStore.Load(file, out _).ImageFormat == "png" && !File.Exists(file + ".tmp"), "overwrite is atomic, no temp left");
            File.WriteAllText(file, "{ not json");
            var quarantined = PrefsStore.Load(file, out var w2);
            Check(w2 is not null && quarantined.ImageFormat == "png" && !File.Exists(file)
                  && Directory.GetFiles(dir, "prefs.json.bad-*").Length == 1, "corrupt file quarantined, defaults loaded");
            File.WriteAllText(file, "{ \"ImageFormat\": \"jpg\", // comment\n \"Unknown\": 1, }");
            Check(PrefsStore.Load(file, out var w3).ImageFormat == "jpg" && w3 is null, "comments, trailing commas, unknown keys tolerated");

            Check(PrefsStore.ReadOnly(file).LastCustomAnnotationColor is null, "older settings have no remembered annotation colour");
            PrefsStore.Save(file, new Preferences { LastCustomAnnotationColor = " #fa0 " });
            var colorPrefs = PrefsStore.Load(file, out var colorWarning);
            Check(colorWarning is null && colorPrefs.SchemaVersion == 1 && colorPrefs.LastCustomAnnotationColor == "#FFAA00" &&
                colorPrefs.Clone().LastCustomAnnotationColor == "#FFAA00", "annotation colour normalizes and survives save, load and copy");
            foreach (string invalid in new[] { "null", "7", "true", "[1,2,3]", "{\"Red\":1}", "\"##FFAA00\"", "\"#12345678\"" })
            {
                string text = $"{{\"SchemaVersion\":1,\"LastCustomAnnotationColor\":{invalid},\"ImageFormat\":\"jpg\"}}";
                File.WriteAllText(file, text);
                var otherSettings = PrefsStore.Load(file, out var warning);
                Check(warning is null && otherSettings.LastCustomAnnotationColor is null && otherSettings.ImageFormat == "jpg" &&
                    File.ReadAllText(file) == text, $"invalid optional annotation colour is ignored without changing settings: {invalid}");
            }

            // The settings file is written by the source-generated serializer, so these
            // checks cover the generated mapping rather than reflection.
            var rich = new Preferences
            {
                Workflows = new() { new WorkflowDef { Name = "  backup  ", Steps = new() { "copy: D:\\Backup" } } },
                RecordingFps = 24,
                EditorBounds = new[] { 10, 20, 800, 600 },
            }.Sanitize();
            PrefsStore.Save(file, rich);
            var richBack = PrefsStore.Load(file, out _);
            Check(richBack.Workflows.Count == 1 && richBack.Workflows[0].Name == "backup" && richBack.Workflows[0].Steps[0] == "copy: D:\\Backup",
                "nested workflow list round-trips through the generated serializer");
            Check(richBack.RecordingFps == 24 && richBack.EditorBounds!.SequenceEqual(new[] { 10, 20, 800, 600 }), "numbers and arrays round-trip");
            string settingsText = File.ReadAllText(file);
            Check(settingsText.Contains("\n") && settingsText.Contains("  \"ImageFormat\""), "settings stay indented and human-readable");

            var original = new Preferences { Workflows = new() { new WorkflowDef { Name = "one" } } };
            var deep = original.Clone();
            deep.Workflows[0].Name = "two";
            Check(original.Workflows[0].Name == "one" && deep.Workflows.Count == 1, "Clone is a deep copy");

            string docJson = MonitorListJson.Serialize(new[]
            {
                new MonitorInfo(1, new RectPx(0, 0, 1920, 1080), 96, true, "DISPLAY1"),
                new MonitorInfo(2, new RectPx(1920, 0, 2560, 1440), 144, false, "DISPLAY2"),
            });
            Check(docJson == "{\"monitors\":[{\"index\":1,\"x\":0,\"y\":0,\"width\":1920,\"height\":1080,\"dpi\":96,\"primary\":true},"
                             + "{\"index\":2,\"x\":1920,\"y\":0,\"width\":2560,\"height\":1440,\"dpi\":144,\"primary\":false}]}",
                "--list-monitors JSON keeps its compact shape and key order");
            Check(!docJson.Contains("\n") && !docJson.Contains(": "), "--list-monitors output stays one line (scripts parse it)");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }

        Tests.Area("Print Screen override record");
        var defs = new Preferences();
        Check(!defs.PrintScreenPriorRecorded && defs.PrintScreenSnippingPrior == -1, "override record starts unrecorded, prior -1");
        string oldFile = Path.Combine(Path.GetTempPath(), "snipit-v01-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(oldFile, "{ \"SchemaVersion\": 1, \"HotkeyMenu\": \"Win+Shift+X\", \"PrintScreenTakeover\": true, \"ImageFormat\": \"jpg\" }");
        var migrated = PrefsStore.Load(oldFile, out var wOld);
        Check(wOld is null && migrated.ImageFormat == "jpg", "v0.1 settings file loads (removed hotkey keys are ignored)");
        Check(!defs.QuickMode && !migrated.QuickMode, "Quick Mode defaults to off for new and existing profiles");
        Check(defs.CaptureLauncherStyle == LauncherActions.Radial && migrated.CaptureLauncherStyle == LauncherActions.Radial,
            "radial launcher defaults for new and existing profiles");
        Check(defs.RadialToolIds.SequenceEqual(RadialLayout.DefaultIds()) && migrated.RadialToolIds.SequenceEqual(RadialLayout.DefaultIds()),
            "radial: old preferences without a layout receive the new Text Capture default");
        migrated.RadialToolIds = RadialLayout.Assign(migrated.RadialToolIds, 0, CommandIds.RecordAudioOptions);
        var clonedLayout = migrated.Clone();
        Check(clonedLayout.RadialToolIds.SequenceEqual(migrated.RadialToolIds) && !ReferenceEquals(clonedLayout.RadialToolIds, migrated.RadialToolIds),
            "radial: cloned settings carry a separate layout copy");
        PrefsStore.Save(oldFile, migrated);
        Check(PrefsStore.Load(oldFile, out var layoutWarning).RadialToolIds.SequenceEqual(migrated.RadialToolIds) && layoutWarning is null,
            "radial: explicit Audio and other slot selections survive save/reload");
        File.WriteAllText(oldFile, "{ \"SchemaVersion\": 1, \"ImageFormat\": \"jpg\", \"CaptureLauncherStyle\": \"Bar\", \"RadialToolIds\": { \"unexpected\": true } }");
        var invalidLayout = PrefsStore.Load(oldFile, out var invalidLayoutWarning);
        Check(invalidLayoutWarning is null && invalidLayout.ImageFormat == "jpg" && invalidLayout.CaptureLauncherStyle == LauncherActions.Bar
            && invalidLayout.RadialToolIds.SequenceEqual(RadialLayout.DefaultIds()), "radial: wrong JSON field type cannot discard unrelated settings");
        File.WriteAllText(oldFile, "{ \"SchemaVersion\": 1, \"ImageFormat\": \"jpg\", \"RadialToolIds\": [\"" + CommandIds.CaptureText + "\", {}, \"" + CommandIds.CaptureText + "\", \"" + CommandIds.RecordAudioOptions + "\", false, null] }");
        invalidLayout = PrefsStore.Load(oldFile, out invalidLayoutWarning);
        Check(invalidLayoutWarning is null && invalidLayout.ImageFormat == "jpg" && invalidLayout.RadialToolIds[0] == CommandIds.CaptureText
            && invalidLayout.RadialToolIds[3] == CommandIds.RecordAudioOptions && invalidLayout.RadialToolIds.Distinct().Count() == RadialLayout.SlotCount,
            "radial: malformed slots preserve valid unique positions and other settings");
        // A 0.48 layout does not opt in, even when a corrupted file contains extra array items.
        var expanded = RadialLayout.Sanitize(migrated.RadialToolIds, 7);
        var themed = new Preferences { RadialOuterCount = 7, RadialToolIds = expanded,
            LauncherTheme = LauncherAppearance.Light, LauncherAccent = LauncherAppearance.Violet, ImageFormat = "jpg" };
        PrefsStore.Save(oldFile, themed);
        var themedBack = PrefsStore.Load(oldFile, out var expandedWarning);
        Check(expandedWarning is null && themedBack.RadialOuterCount == 7 && themedBack.RadialToolIds.SequenceEqual(expanded)
            && themedBack.LauncherTheme == LauncherAppearance.Light && themedBack.LauncherAccent == LauncherAppearance.Violet,
            "expanded radial and appearance round-trip through the generated serializer");
        Check(themedBack.Clone().RadialToolIds.SequenceEqual(expanded) && themedBack.Clone().RadialOuterCount == 7,
            "expanded settings clone retains each extra slot");
        foreach (string bad in new[] { "null", "true", "99", "-2", "{}", "[6]", "\"7\"" })
        {
            File.WriteAllText(oldFile, $"{{\"SchemaVersion\":1,\"ImageFormat\":\"jpg\",\"RadialOuterCount\":{bad},\"LauncherTheme\":{bad},\"LauncherAccent\":{bad},\"RadialToolIds\":[\"{string.Join("\",\"", expanded)}\"]}}");
            var recovered = PrefsStore.Load(oldFile, out var recoverWarning);
            Check(recoverWarning is null && recovered.ImageFormat == "jpg" && recovered.RadialOuterCount == 5
                && recovered.RadialToolIds.SequenceEqual(expanded.Take(6)) && recovered.LauncherTheme == LauncherAppearance.Dark
                && recovered.LauncherAccent == LauncherAppearance.Blue,
                $"invalid expansion/appearance fields preserve other preferences: {bad}");
        }
        Check(new Preferences { CaptureLauncherStyle = "unknown" }.Sanitize().CaptureLauncherStyle == LauncherActions.Radial,
            "invalid launcher style falls back to radial");
        migrated.CaptureLauncherStyle = LauncherActions.Bar;
        PrefsStore.Save(oldFile, migrated);
        Check(PrefsStore.Load(oldFile, out _).CaptureLauncherStyle == LauncherActions.Bar, "classic capture bar choice survives reload");
        migrated.QuickMode = true;
        PrefsStore.Save(oldFile, migrated);
        Check(PrefsStore.Load(oldFile, out var quickWarning).QuickMode && quickWarning is null, "Quick Mode survives save and reload");
        File.Delete(oldFile);
        string recFile = Path.Combine(Path.GetTempPath(), "snipit-rec-" + Guid.NewGuid().ToString("N") + ".json");
        PrefsStore.Save(recFile, new Preferences { PrintScreenPriorRecorded = true, PrintScreenSnippingPrior = 1 });
        var recBack = PrefsStore.Load(recFile, out _);
        Check(recBack.PrintScreenPriorRecorded && recBack.PrintScreenSnippingPrior == 1, "override record round-trips through save/load");
        File.Delete(recFile);

        Tests.Area("FixedRegion");
        var desk = new RectPx(0, -300, 4480, 1440);
        Check(FixedRegion.Place(1280, 720, 2000, 400, desk) == new RectPx(1360, 40, 1280, 720), "centred on cursor");
        Check(FixedRegion.Place(1280, 720, 0, -300, desk) == new RectPx(0, -300, 1280, 720), "clamped to top-left corner");
        Check(FixedRegion.Place(1280, 720, 99999, 99999, desk) == new RectPx(3200, 420, 1280, 720), "clamped to bottom-right corner");
        Check(FixedRegion.Place(9000, 9000, 10, 10, desk) == desk, "oversized request shrinks to the desktop");
        Check(FixedRegion.ClampSize(1) == 16 && FixedRegion.ClampSize(99999) == 16384 && FixedRegion.ClampSize(800) == 800, "size clamp");

        Tests.Area("IntervalPlan");
        Check(IntervalPlan.SanitizeSeconds(0) == 1 && IntervalPlan.SanitizeSeconds(999999) == 86400 && IntervalPlan.SanitizeSeconds(30) == 30, "seconds clamp");
        Check(IntervalPlan.FolderName(new DateTime(2026, 11, 12, 9, 8, 7)) == "Interval-20261112-090807", "folder name");
        Check(IntervalPlan.FrameName(7, ".png") == "frame-00007.png", "frame name");
        Check(string.CompareOrdinal(IntervalPlan.FrameName(9, "png"), IntervalPlan.FrameName(10, "png")) < 0, "frames sort in order");

        var pk = new Preferences { FixedWidth = 1, FixedHeight = 99999, IntervalSeconds = 0 }.Sanitize();
        Check(pk.FixedWidth == 16 && pk.FixedHeight == 16384 && pk.IntervalSeconds == 1, "sanitize new fields");
        Check(AppStateMachine.ForMode(PickMode.FixedRegion) == AppState.RegionPicking, "fixed region counts as region picking");

        Tests.Area("ImageFormats");
        Check(ImageFormats.Normalize("PNG") == "png" && ImageFormats.Normalize(".Jpg") == "jpg", "normalize case and leading dot");
        Check(ImageFormats.Normalize("jpeg") == "jpg" && ImageFormats.Normalize(".JPEG") == "jpg", "jpeg alias canonicalises to jpg");
        Check(ImageFormats.Normalize("TIFF") == "tif" && ImageFormats.Normalize(".tiff") == "tif", "tiff alias canonicalises to tif");
        Check(ImageFormats.Normalize(" bmp ") == "bmp" && ImageFormats.Normalize("gif") == "gif" && ImageFormats.Normalize("tif") == "tif", "bmp/gif/tif supported");
        Check(ImageFormats.Normalize("webp") is null && ImageFormats.Normalize("") is null && ImageFormats.Normalize(null) is null, "unsupported/empty format -> null");
        Check(ImageFormats.All.SequenceEqual(new[] { "png", "jpg", "bmp", "gif", "tif", "pdf", "apng", "tga" }), "format list is png/jpg/bmp/gif/tif/pdf/apng/tga");
        Check(ImageFormats.FromPath(@"C:\shots\a.BMP", "png") == "bmp" && ImageFormats.FromPath("a.jpeg", "png") == "jpg", "format from path extension");
        Check(ImageFormats.FromPath("a.tiff", "png") == "tif" && ImageFormats.FromPath("a.gif", "jpg") == "gif", "tiff/gif path extensions");
        Check(ImageFormats.FromPath("a.webp", "bmp") == "bmp" && ImageFormats.FromPath("noext", "gif") == "gif", "unknown/missing extension falls back to preference");
        Check(ImageFormats.FromPath("noext", "junk") == "png", "invalid fallback falls back to png");
        Check(ImageFormats.FlattensAlpha("jpg") && ImageFormats.FlattensAlpha("bmp") && ImageFormats.FlattensAlpha("gif")
              && !ImageFormats.FlattensAlpha("png") && !ImageFormats.FlattensAlpha("tif"), "alpha flattened for jpg/bmp/gif (pdf checked with its own section)");
        Check(new Preferences { ImageFormat = "bmp" }.Sanitize().Extension == "bmp"
              && new Preferences { ImageFormat = "GIF" }.Sanitize().ImageFormat == "gif", "sanitize: bmp kept, case normalised");
        Check(new Preferences { ImageFormat = "jpeg" }.Sanitize().Extension == "jpg"
              && new Preferences { ImageFormat = "tiff" }.Sanitize().Extension == "tif"
              && new Preferences { ImageFormat = "webp" }.Sanitize().Extension == "png", "sanitize: aliases canonicalise, unsupported -> png");
        Check(OutputNaming.FileName(new DateTime(2026, 11, 12, 9, 8, 7, 6), "jpeg") == "20261112-090807-006.jpg"
              && OutputNaming.FileName(new DateTime(2026, 11, 12, 9, 8, 7, 6), ".GIF") == "20261112-090807-006.gif"
              && OutputNaming.FileName(new DateTime(2026, 11, 12, 9, 8, 7, 6), "bogus") == "20261112-090807-006.png", "file names use canonical extension");
        Check(IntervalPlan.FrameName(3, "tiff") == "frame-00003.tif", "interval frame name canonicalises extension");

        Tests.Area("OutputNaming");
        Check(OutputNaming.FileName(new DateTime(2026, 11, 12, 9, 8, 7, 6), "png") == "20261112-090807-006.png", "timestamp name");
        Check(OutputNaming.ResolveFolder("", @"C:\Users\x\Pictures") == @"C:\Users\x\Pictures" && OutputNaming.ResolveFolder("  ", @"C:\Users\x\Pictures") == @"C:\Users\x\Pictures" && OutputNaming.ResolveFolder("D:\\shots", "x") == "D:\\shots", "output folder resolution: unset = Pictures, set wins");
        Tests.Area("PortableCaptureOutput");
        string oldData = Path.Combine(Path.GetTempPath(), "Original package", "Data");
        string movedData = Path.Combine(Path.GetTempPath(), "Moved package", "Data");
        string nested = Path.Combine("Custom captures", "2026");
        var portablePrefs = new Preferences { OutputFolder = Path.Combine(oldData, nested) };
        Check(PortableCaptureOutput.RebaseAndRemember(portablePrefs, oldData)
            && portablePrefs.PortableOutput?.Relative == nested, "legacy local absolute path is recorded in place");
        portablePrefs = portablePrefs.Clone();
        Check(PortableCaptureOutput.RebaseAndRemember(portablePrefs, movedData)
            && portablePrefs.OutputFolder == Path.Combine(movedData, nested), "stored output follows relocated Data even if original still exists");
        Check(!PortableCaptureOutput.RebaseAndRemember(portablePrefs, movedData), "normalization is idempotent");
        string thirdData = Path.Combine(Path.GetTempPath(), "Third package", "Data");
        Check(PortableCaptureOutput.RebaseAndRemember(portablePrefs, thirdData)
            && portablePrefs.OutputFolder == Path.Combine(thirdData, nested), "second relocation follows the current package");
        portablePrefs.OutputFolder = Path.Combine(oldData + "-external", nested);
        PortableCaptureOutput.Remember(portablePrefs, thirdData);
        Check(portablePrefs.PortableOutput is null && !PortableCaptureOutput.RebaseAndRemember(portablePrefs, movedData),
            "external folder, including same-prefix sibling, stays absolute");
        var changedByHand = new Preferences { OutputFolder = Path.Combine(oldData, nested) };
        PortableCaptureOutput.Remember(changedByHand, oldData);
        changedByHand.OutputFolder = Path.Combine(oldData + "-external", nested);
        Check(PortableCaptureOutput.RebaseAndRemember(changedByHand, movedData)
            && changedByHand.OutputFolder == Path.Combine(oldData + "-external", nested)
            && changedByHand.PortableOutput is null, "manual change cannot reuse marker");
        var legacyMoved = new Preferences { OutputFolder = Path.Combine(oldData, nested) };
        Check(!PortableCaptureOutput.RebaseAndRemember(legacyMoved, movedData)
            && legacyMoved.OutputFolder == Path.Combine(oldData, nested), "no guessing when migration occurs after move");
        var rootPrefs = new Preferences { OutputFolder = oldData };
        PortableCaptureOutput.Remember(rootPrefs, oldData);
        Check(rootPrefs.PortableOutput?.Relative == "."
            && PortableCaptureOutput.RebaseAndRemember(rootPrefs, movedData)
            && rootPrefs.OutputFolder == movedData, "Data directory itself follows package");
        foreach (string unsafeRelative in new[] { "../outside", "C:/outside", "safe/../outside", "safe:stream", "foo." })
        {
            var unsafePrefs = new Preferences { OutputFolder = Path.Combine(oldData, nested),
                PortableOutput = new PortableCaptureOutput(Path.Combine(oldData, nested), unsafeRelative, oldData) };
            PortableCaptureOutput.RebaseAndRemember(unsafePrefs, movedData);
            Check(unsafePrefs.OutputFolder == Path.Combine(oldData, nested) && unsafePrefs.PortableOutput is null,
                "invalid marker rejected: " + unsafeRelative);
        }
        var forgedMarker = new Preferences { OutputFolder = Path.Combine(oldData, nested),
            PortableOutput = new PortableCaptureOutput(Path.Combine(oldData, nested), ".", oldData) };
        PortableCaptureOutput.RebaseAndRemember(forgedMarker, movedData);
        Check(forgedMarker.OutputFolder == Path.Combine(oldData, nested) && forgedMarker.PortableOutput is null,
            "marker must describe exact original Data-relative path");
        var installedPrefs = new Preferences { OutputFolder = oldData };
        PortableCaptureOutput.Remember(installedPrefs, oldData);
        Check(!PortableCaptureOutput.RebaseAndRemember(installedPrefs, null) && installedPrefs.OutputFolder == oldData,
            "installed copy does not relocate");
        var defaultPrefs = new Preferences();
        Check(!PortableCaptureOutput.RebaseAndRemember(defaultPrefs, movedData) && defaultPrefs.OutputFolder == "",
            "unset output retains Pictures default");

        var fixtureTime = new DateTime(2026, 11, 12, 9, 8, 7, 6);
        string root = Path.Combine("fixtures", "captures"), dated = Path.Combine(root, "2026", "11");
        Check(OutputNaming.Automatic(root, "", "", "recording-20261112-090807.mp4", fixtureTime, _ => false)
            == Path.Combine(root, "recording-20261112-090807.mp4"), "blank patterns retain old recording names");
        Check(OutputNaming.Automatic(root, "{yyyy}/{MM}", "Screen-{n}", "backup.png", fixtureTime,
            p => p == Path.Combine(dated, "Screen-1.png")) == Path.Combine(dated, "Screen-2.png"),
            "custom name and folder choose the first unused numbered file");
        Check(NamePattern.ResolveFolder(root, "../{date}", fixtureTime) == Path.Combine(root, "capture", "20261112"),
            "folder templates cannot navigate out of the selected output folder");

        Tests.Area("GifPlan");
        Check(GifPlan.DelayHundredths(5) == 500 && GifPlan.DelayHundredths(1) == 100, "delay seconds -> hundredths");
        Check(GifPlan.DelayHundredths(0) == GifPlan.MinDelayHundredths && GifPlan.DelayHundredths(10_000) == 65_535, "delay clamped to GIF field range");
        Check(GifPlan.FileName == "animation.gif" && GifPlan.IsAnimatedFormat("gif") && !GifPlan.IsAnimatedFormat("png"), "animated run only for gif");

    }
}
