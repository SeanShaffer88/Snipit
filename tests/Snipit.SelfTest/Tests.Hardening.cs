using Snipit.Core;

namespace Snipit.SelfTest;

// Hardening checks. Each file is one area; Program.cs runs them in order.
static partial class Tests
{
    internal static void Hardening()
    {
        Tests.Area("Theme contrast (TesselGUI r3 palette, copied from TesselTheme.cs)");
        double Cr(string a, string b) { ContrastRatio.TryParse(a, out var ca); ContrastRatio.TryParse(b, out var cb); return ContrastRatio.Between(ca, cb); }
        Check(Math.Abs(Cr("#000000", "#FFFFFF") - 21.0) < 0.01, "contrast formula: black/white = 21");
        foreach (var surface in new[] { "#17171A", "#232326", "#1F1F22" })
        {
            Check(Cr("#E6E3E1", surface) >= 4.5, $"foreground text on {surface} >= 4.5");
            Check(Cr("#A3A0A4", surface) >= 4.5, $"muted text on {surface} >= 4.5");
            Check(Cr("#E8939F", surface) >= 3.0, $"focus ring (#E8939F) on {surface} >= 3");
        }
        Check(Cr("#E8939F", "#960018") >= 3.0, "focus ring on action button fill >= 3");
        Check(Cr("#FFFFFF", "#960018") >= 4.5 && Cr("#FFFFFF", "#7E0014") >= 4.5, "white text on action fills >= 4.5");
        Check(Cr("#960018", "#1B1B1D") < 3.0, "old focus colour #960018 stays below 3:1 (why it was replaced)");

        Tests.Area("Hardening: CLI args, workflow quoting and trust, log policy");
        var cargs = new[] { "--out", "--clean", "--fullscreen" };
        Check(!CliArgs.Has(cargs, "--clean") && CliArgs.Has(cargs, "--fullscreen") && CliArgs.Value(cargs, "--out") is null, "flag in a value slot is not a flag");
        Check(CliArgs.Value(new[] { "--out", @"C:\a b\x.png" }, "--out") == @"C:\a b\x.png" && CliArgs.Value(new[] { "--out" }, "--out") is null, "value lookup");
        Check(CliArgs.Has(new[] { "--FULLSCREEN" }, "--fullscreen") && CliArgs.TakesValue("--record") && !CliArgs.TakesValue("--all"), "case-insensitive; value flags known");
        string sep = Path.DirectorySeparatorChar.ToString(), spDir = sep + "My Shots", spFile = spDir + sep + "a.png", plainFile = sep + "s" + sep + "a.png";
        Check(WorkflowPlan.ExpandArgs("-i %path% -o %dir%" + sep + "out.png", spFile) == "-i \"" + spFile + "\" -o \"" + spDir + "\"" + sep + "out.png", "unquoted placeholders get quoted");
        Check(WorkflowPlan.ExpandArgs("\"%path%\"", spFile) == "\"" + spFile + "\"", "already-quoted placeholders stay raw");
        Check(WorkflowPlan.ExpandArgs("%name%.%ext%", plainFile) == "a.png" && WorkflowPlan.ExpandArgs("%unknown%", plainFile) == "%unknown%", "plain values unquoted; unknown placeholder untouched");
        Check(WorkflowPlan.QuoteArg(@"C:\dir with space\") == "\"C:\\dir with space\\\\\"", "trailing backslash doubled inside quotes");
        var tp = new Preferences { ExternalEditorPath = @"C:\e.exe", Workflows = new() { new WorkflowDef { Name = "w", Steps = new() { "run: x.exe|%path%" } } } };
        var tkey = new byte[32]; for (int i = 0; i < 32; i++) tkey[i] = (byte)(i + 1);
        var tkey2 = new byte[32]; for (int i = 0; i < 32; i++) tkey2[i] = (byte)(100 + i);
        Check(WorkflowTrust.IsTampered(tp, tkey), "blank trust hash with an editor and a run step is NOT trusted");
        Check(!WorkflowTrust.IsTampered(new Preferences(), tkey), "blank trust hash with nothing to launch is fine");
        Check(!WorkflowTrust.IsTampered(new Preferences { Workflows = new() { new WorkflowDef { Name = "c", Steps = new() { "copy: D:\\x", "effect: Grayscale" } } } }, tkey), "blank hash with only non-launching steps is fine");
        WorkflowTrust.Approve(tp, tkey);
        Check(!WorkflowTrust.IsTampered(tp, tkey), "approved settings are trusted");
        Check(WorkflowTrust.IsTampered(tp, tkey2), "a hash made with another key (another PC or planted file) is rejected");
        tp.Workflows[0].Steps[0] = "run: evil.exe|%path%";
        Check(WorkflowTrust.IsTampered(tp, tkey), "changed run step is detected");
        WorkflowTrust.Approve(tp, tkey); tp.ExternalEditorPath = @"C:\other.exe";
        Check(WorkflowTrust.IsTampered(tp, tkey), "changed editor path is detected");
        WorkflowTrust.Approve(tp, tkey); tp.ImageFormat = "jpg"; tp.IntervalSeconds = 9;
        Check(!WorkflowTrust.IsTampered(tp, tkey), "unrelated settings do not trip the check");
        var legacyTrust = new Preferences { ExternalEditorPath = @"C:\e.exe", WorkflowTrust = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 1 })) };
        Check(WorkflowTrust.IsTampered(legacyTrust, tkey), "an old unkeyed hash no longer validates (one re-approval after upgrade)");
        var noKeyThrown = false; try { WorkflowTrust.Compute(tp, Array.Empty<byte>()); } catch (ArgumentException) { noKeyThrown = true; }
        Check(noKeyThrown, "an empty key is rejected");
        Check(WorkflowTrust.Launches("run") && WorkflowTrust.Launches("editor") && !WorkflowTrust.Launches("copy"), "which steps launch programs");
        Check(!LogPolicy.ShouldRoll(LogPolicy.MaxFileBytes - 1) && LogPolicy.ShouldRoll(LogPolicy.MaxFileBytes), "log roll threshold");
        Check(LogPolicy.Sanitize("a\r\nb\0c") == "a\\r\\nb c", "log lines: CR/LF escaped, other control chars spaced");
        Check(LogPolicy.Sanitize("") == "" && LogPolicy.Sanitize(null) == "" && LogPolicy.Sanitize("plain") == "plain", "log sanitize: empty/null/plain unchanged");
        Check(LogPolicy.Sanitize("login failed password=hunter2 retrying") == "login failed password=[redacted] retrying", "log redaction: password assignment value removed, label kept");
        Check(LogPolicy.Sanitize("token: abc123") == "token: [redacted]", "log redaction: token assignment value removed");
        Check(LogPolicy.Sanitize("Authorization: Bearer abc.def-123") == "Authorization: [redacted]", "log redaction: bearer credential removed");
        Check(LogPolicy.Sanitize("key sk_live_9f8c7b6a5e4d3c2b1a0f end") == "key [redacted] end", "log redaction: prefixed service key removed");
        Check(LogPolicy.Sanitize("hash 9f8c7b6a5e4d3c2b1a0f9e8c7b6a done") == "hash [redacted] done", "log redaction: long letter+digit token removed");
        Check(LogPolicy.Sanitize("word abcdefghijklmnopqrstuvwxyz stays") == "word abcdefghijklmnopqrstuvwxyz stays", "log redaction: a plain long word (no digits) is not a token");
        Check(LogPolicy.Sanitize("capture saved to C:\\shots\\a.png (1200x900)") == "capture saved to C:\\shots\\a.png (1200x900)", "log redaction: ordinary capture lines unchanged");
        Check(LogPolicy.Redact("nothing secret here") == "nothing secret here", "log redaction: clean text passes through verbatim");
        string lockFile = Path.Combine(Path.GetTempPath(), "snipit-lock-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            PrefsStore.Save(lockFile, new Preferences { WorkflowsLocked = true });
            string tj = File.ReadAllText(lockFile);
            Check(!tj.Contains("WorkflowsLocked") && tj.Contains("WorkflowTrust"), "lock flag is never written to settings");
        }
        finally { try { File.Delete(lockFile); } catch (IOException) { } }

        Tests.Area("v0.12: colour formats");
        Check(ColorFormat.Format("HEX", 255, 128, 0) == "FF8000" && ColorFormat.Format("RGB", 255, 128, 0) == "rgb(255, 128, 0)" && ColorFormat.Format("HTML", 255, 128, 0) == "#FF8000", "colour hex/rgb/html");
        Check(ColorFormat.Format("C++", 0x11, 0x22, 0x33) == "0x332211" && ColorFormat.Format("Delphi", 0x11, 0x22, 0x33) == "$00332211", "colour C++/Delphi BGR order");
        Check(ColorFormat.Next("HEX") == "RGB" && ColorFormat.Next("Delphi") == "HEX" && ColorFormat.Next("bogus") == "RGB" && ColorFormat.Sanitize("x") == "HEX", "format cycling and sanitising");
        Check(ColorFormat.TryParseHex("#fa0", out var hc2) && hc2 == ((byte)0xFF, (byte)0xAA, (byte)0x00) && !ColorFormat.TryParseHex("zz", out _), "hex parse (short form)");
        var gr2 = ColorFormat.Gradient((0, 0, 0), (255, 255, 255), 3);
        Check(gr2.Length == 3 && gr2[1] == ((byte)128, (byte)128, (byte)128) && ColorFormat.Gradient((0, 0, 0), (1, 1, 1), 1).Length == 2, "gradient");
        Check(new Preferences { ColorFormatName = "nope" }.Sanitize().ColorFormatName == "HEX", "prefs sanitise colour format");

    }
}
