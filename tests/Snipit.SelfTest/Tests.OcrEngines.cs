using Snipit.Core;

namespace Snipit.SelfTest;

// OCR engine choice, routing, fallback notice, LensText paths and JSON,
// and the per-monitor DPI map. Each file is one area; Program.cs runs them in order.
static partial class Tests
{
    internal static void OcrEngines()
    {
        OcrChoiceAndPrefs();
        OcrRouting();
        LensTextLookup();
        LensTextResultJson();
        DpiMap();
    }

    private static void OcrChoiceAndPrefs()
    {
        Tests.Area("OcrEngines");
        Check(OcrEngineChoice.Parse(null) == OcrEngineKind.WindowsOcr, "engine: no value -> Windows OCR");
        Check(OcrEngineChoice.Parse("junk") == OcrEngineKind.WindowsOcr, "engine: bad value -> Windows OCR");
        Check(OcrEngineChoice.Parse("LensText") == OcrEngineKind.LensText, "engine: LensText parses");
        Check(OcrEngineChoice.Parse("lenstext") == OcrEngineKind.LensText, "engine: parse ignores case");
        Check(OcrEngineChoice.Name(OcrEngineKind.LensText) == "LensText"
              && OcrEngineChoice.Name(OcrEngineKind.WindowsOcr) == "WindowsOcr", "engine: stored names");
        Check(OcrEngineChoice.Display(OcrEngineKind.WindowsOcr) == "Windows OCR"
              && OcrEngineChoice.Display(OcrEngineKind.LensText) == "LensText", "engine: display names");

        var clean = new Preferences { OcrEngine = "bogus", LensTextFolder = "  D:\\Tools\\LensText  " }.Sanitize();
        Check(clean.OcrEngine == "WindowsOcr", "prefs: bad engine value falls back to Windows OCR");
        Check(clean.LensTextFolder == "D:\\Tools\\LensText", "prefs: LensText folder is trimmed");
        Check(new Preferences().OcrEngine == "WindowsOcr" && new Preferences().LensTextFolder == "", "prefs: engine defaults");

        string dir = Path.Combine(Path.GetTempPath(), "snipit-selftest-ocr-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "prefs.json");
        try
        {
            PrefsStore.Save(file, new Preferences { OcrEngine = "LensText", LensTextFolder = "D:\\Tools\\LensText" });
            var back = PrefsStore.Load(file, out var w);
            Check(w is null && back.OcrEngine == "LensText" && back.LensTextFolder == "D:\\Tools\\LensText",
                "prefs: engine choice and LensText folder round-trip");
            Check(File.ReadAllText(file).Contains("\"OcrEngine\""), "prefs: engine choice is in the settings file");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (Exception) { } }
    }

    private static void OcrRouting()
    {
        Tests.Area("OcrRouting");
        var words = new List<OcrWord> { new("hello", new RectPx(0, 0, 30, 10)) };
        Func<Task<OcrAttempt>> lensOk = () => Task.FromResult(OcrAttempt.Ok(words));
        Func<Task<OcrAttempt>> lensMissingDll = () => Task.FromResult(OcrAttempt.Fail("LensText is not installed. The file lenstext.dll was not found."));
        Func<Task<OcrAttempt>> lensBadModel = () => Task.FromResult(OcrAttempt.Fail("LensText language data is not installed."));
        Func<Task<OcrAttempt>> lensThrows = () => throw new InvalidOperationException("create failed");
        Func<Task<OcrAttempt>> winOk = () => Task.FromResult(OcrAttempt.Ok(words));
        Func<Task<OcrAttempt>> winFail = () => Task.FromResult(OcrAttempt.Fail("No OCR language is installed."));

        var direct = OcrRouter.RouteAsync(OcrEngineKind.WindowsOcr, lensOk, winOk).GetAwaiter().GetResult();
        Check(direct.Used == OcrEngineKind.WindowsOcr && !direct.FellBack && direct.Attempt.Worked,
            "route: Windows OCR picked -> Windows OCR runs");
        Check(OcrNotice.ForOutcome(direct) == "Windows OCR read this capture.", "route: success text names Windows OCR");

        var lens = OcrRouter.RouteAsync(OcrEngineKind.LensText, lensOk, winOk).GetAwaiter().GetResult();
        Check(lens.Used == OcrEngineKind.LensText && !lens.FellBack && lens.Attempt.Worked,
            "route: LensText picked and well -> LensText runs");
        Check(OcrNotice.ForOutcome(lens) == "LensText read this capture.", "route: success text names LensText");

        var missing = OcrRouter.RouteAsync(OcrEngineKind.LensText, lensMissingDll, winOk).GetAwaiter().GetResult();
        Check(missing.FellBack && missing.Used == OcrEngineKind.WindowsOcr && missing.Attempt.Worked,
            "route: DLL missing -> fallback to Windows OCR");
        Check(missing.LensTextError is not null && missing.LensTextError.Contains("lenstext.dll"),
            "route: fallback keeps the LensText reason");
        Check(OcrNotice.ForOutcome(missing) == "LensText failed. Windows OCR read this capture.",
            "route: fallback text says LensText failed and Windows OCR was used");
        Check(OcrNotice.ForOutcome(missing) == OcrNotice.LensTextFallbackText, "route: fallback text is the pinned text");

        var badModel = OcrRouter.RouteAsync(OcrEngineKind.LensText, lensBadModel, winOk).GetAwaiter().GetResult();
        Check(badModel.FellBack && badModel.Used == OcrEngineKind.WindowsOcr,
            "route: model error -> fallback to Windows OCR");
        Check(OcrNotice.ForOutcome(badModel) == OcrNotice.LensTextFallbackText,
            "route: model error fallback text is the same");

        var threw = OcrRouter.RouteAsync(OcrEngineKind.LensText, lensThrows, winOk).GetAwaiter().GetResult();
        Check(threw.FellBack && threw.Attempt.Worked, "route: LensText throws -> fallback, no crash");

        var bothDown = OcrRouter.RouteAsync(OcrEngineKind.LensText, lensBadModel, winFail).GetAwaiter().GetResult();
        Check(bothDown.Used is null && !bothDown.Attempt.Worked && bothDown.Attempt.Error is not null,
            "route: both engines fail -> the Windows OCR error is the answer");

        var winDown = OcrRouter.RouteAsync(OcrEngineKind.WindowsOcr, lensOk, winFail).GetAwaiter().GetResult();
        Check(winDown.Used is null && !winDown.Attempt.Worked, "route: Windows OCR picked and down -> error, no LensText surprise");

        // The result panel text: the engine line leads, on success and on fallback.
        var readOk = TextRead.From(words) with { Notice = OcrNotice.ForOutcome(lens) };
        Check(TextRead.Explain(readOk, true).StartsWith("LensText read this capture.", StringComparison.Ordinal),
            "panel: LensText success names the engine first");
        var readFallback = TextRead.From(words) with { Notice = OcrNotice.ForOutcome(missing) };
        Check(TextRead.Explain(readFallback, true).StartsWith("LensText failed. Windows OCR read this capture.", StringComparison.Ordinal),
            "panel: fallback names the failure first");
        var readWin = TextRead.From(words) with { Notice = OcrNotice.ForOutcome(direct) };
        Check(TextRead.Explain(readWin, false).StartsWith("Windows OCR read this capture.", StringComparison.Ordinal),
            "panel: Windows OCR success names the engine first");
    }

    private static void LensTextLookup()
    {
        Tests.Area("LensTextPaths");
        string prog = Path.Combine("C:", "Snipit");
        string user = Path.Combine("D:", "Lens");
        var candidates = LensTextPaths.DllCandidates(prog, user);
        Check(candidates.Count == 4, "paths: four candidates in order");
        Check(candidates[0] == Path.Combine(prog, "lenstext", "lenstext.dll"), "paths: bundled folder first");
        Check(candidates[1] == Path.Combine(user, "lenstext.dll"), "paths: user folder second");
        Check(candidates[2] == Path.Combine(user, "lenstext", "lenstext.dll"), "paths: user lenstext subfolder third");
        Check(candidates[3] == Path.Combine(prog, "lenstext.dll"), "paths: program folder last");
        Check(LensTextPaths.DllCandidates(prog, "").Count == 2, "paths: no user folder -> two candidates");
        Check(LensTextPaths.DllCandidates(prog, null).Count == 2, "paths: null user folder -> two candidates");

        string? hit = LensTextPaths.ResolveDll(candidates, p => p == candidates[2]);
        Check(hit == candidates[2], "paths: resolve finds the first file that exists");
        Check(LensTextPaths.ResolveDll(candidates, _ => false) is null, "paths: no file -> null, Snipit still works");
        Check(LensTextPaths.ResolveDll(candidates, _ => true) == candidates[0], "paths: first hit wins");

        string dll = Path.Combine(Path.GetTempPath(), "lens", "lenstext.dll");
        Check(LensTextPaths.ModelDirFor(dll) == Path.Combine(Path.GetTempPath(), "lens", "tessdata"), "paths: model folder sits beside the DLL");
        Check(LensTextPaths.ModelPresent("x", _ => false, _ => Array.Empty<string>()) == false, "model: missing folder -> not present");
        Check(LensTextPaths.ModelPresent("x", _ => true, _ => new[] { "notes.txt" }) == false, "model: folder with no language file -> not present");
        Check(LensTextPaths.ModelPresent("x", _ => true, _ => new[] { "eng.traineddata" }) == true, "model: language file -> present");
    }

    private static void LensTextResultJson()
    {
        Tests.Area("LensTextJson");
        string withWords = """{"version":"1.0","text":"hello world\n","words":[{"text":"hello","bbox":{"x":1,"y":2,"w":30,"h":10},"confidence":95.0,"level":"word"},{"text":"world","bbox":{"x":40,"y":2,"w":32,"h":10},"confidence":93.0,"level":"word"}],"engine":"tesseract","language":"eng"}""";
        Check(LensTextJson.TryParse(withWords, 100, 40, out var words, out var e1) && e1 is null
              && words.Count == 2 && words[0].Text == "hello" && words[0].Rect == new RectPx(1, 2, 30, 10)
              && words[1].Rect.X == 40, "json: word boxes parse");
        Check(OcrText.Assemble(words) == "hello world", "json: LensText words assemble like Windows OCR words");

        string withBlocks = """{"text":"one line\n","blocks":[{"text":"one line","bbox":{"x":0,"y":0,"w":80,"h":12},"confidence":90.0,"level":"line"}]}""";
        Check(LensTextJson.TryParse(withBlocks, 100, 40, out var blocks, out _) && blocks.Count == 1 && blocks[0].Text == "one line",
            "json: blocks act as words when no word array");

        string textOnly = """{"text":"first\nsecond\n","blocks":[]}""";
        Check(LensTextJson.TryParse(textOnly, 100, 40, out var plain, out _) && plain.Count == 2
              && plain[0].Text == "first" && plain[1].Text == "second" && plain[1].Rect.Y > plain[0].Rect.Y,
            "json: text with no boxes still gives the lines");

        Check(!LensTextJson.TryParse("{ not json", 100, 40, out _, out var badError) && badError is not null,
            "json: bad JSON is an error, not an empty read");
        Check(!LensTextJson.TryParse("", 100, 40, out _, out var emptyError) && emptyError is not null,
            "json: empty result is an error");
        Check(LensTextJson.TryParse("""{"text":"","words":[]}""", 100, 40, out var none, out _) && none.Count == 0,
            "json: a clean empty read is not an error");
    }

    private static void DpiMap()
    {
        Tests.Area("DpiMapping");
        // A simulated mix: 100% at the origin, 150% to its right, 200% to the right of that.
        var at100 = new MonitorInfo(1, new RectPx(0, 0, 1920, 1080), 96, true, "A");
        var at150 = new MonitorInfo(2, new RectPx(1920, 0, 2560, 1440), 144, false, "B");
        var at200 = new MonitorInfo(3, new RectPx(4480, -200, 2560, 1440), 192, false, "C");
        var mix = new[] { at100, at150, at200 };

        Check(DpiMapping.DipToPhysical(100, 96) == 100, "dpi: 100% is one to one");
        Check(DpiMapping.DipToPhysical(100, 144) == 150, "dpi: 150% scales by 1.5");
        Check(DpiMapping.DipToPhysical(100, 192) == 200, "dpi: 200% scales by 2");
        Check(DpiMapping.DipToPhysical(1, 144) == 2, "dpi: half a pixel rounds away from zero");
        Check(DpiMapping.PhysicalToDip(150, 144) == 100.0, "dpi: physical to DIP at 150%");

        // A box drawn in DIP on the 150% monitor: edges map, so the span is exact.
        var on150 = DpiMapping.DipRectToPhysical(100, 100, 200, 100, at150);
        Check(on150 == new RectPx(1920 + 150, 150, 300, 150), "dpi: DIP box on the 150% monitor maps to physical pixels");
        var on200 = DpiMapping.DipRectToPhysical(10, 10, 50, 50, at200);
        Check(on200 == new RectPx(4480 + 20, -200 + 20, 100, 100), "dpi: DIP box on the 200% monitor maps with its origin");
        var on100 = DpiMapping.DipRectToPhysical(33, 44, 55, 66, at100);
        Check(on100 == new RectPx(33, 44, 55, 66), "dpi: DIP box on the 100% monitor is unchanged");

        // Round trips at each scale in the mix.
        foreach (var m in mix)
        {
            var phys = DpiMapping.DipRectToPhysical(40, 30, 120, 90, m);
            var back = DpiMapping.PhysicalRectToDip(phys, m);
            Check(back == (40.0, 30.0, 120.0, 90.0), $"dpi: round trip at {m.ScalePercent}%");
        }

        // A physical point is read in the DIP of the monitor that holds it.
        var p150 = DpiMapping.PhysicalPointToDip(mix, 1920 + 300, 300);
        Check(p150.Monitor == at150 && p150.X == 200.0 && p150.Y == 200.0, "dpi: point on the 150% monitor uses its scale");
        var p200 = DpiMapping.PhysicalPointToDip(mix, 4480 + 400, 200);
        Check(p200.Monitor == at200 && p200.X == 200.0 && p200.Y == 200.0, "dpi: point on the 200% monitor uses its scale");
        var p100 = DpiMapping.PhysicalPointToDip(mix, 500, 500);
        Check(p100.Monitor == at100 && p100.X == 500.0 && p100.Y == 500.0, "dpi: point on the 100% monitor is unchanged");

        // The capture side stays physical: placements for a rect that spans
        // the 100%/150% seam split at the seam, in physical pixels.
        var span = new RectPx(1800, 100, 400, 200);
        var places = VirtualDesktop.Placements(span, mix);
        Check(places.Count == 2 && places[0].Source == new RectPx(1800, 100, 120, 200)
              && places[1].Source == new RectPx(1920, 100, 280, 200)
              && places[1].DestX == 120, "dpi: a box over the seam splits at the seam in physical pixels");
    }
}
