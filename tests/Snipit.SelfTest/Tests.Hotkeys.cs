using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    internal static void Hotkeys()
    {
        Area("Capture shortcut state");
        var defaultKey = CaptureHotkey.Parse(null);
        var alternate = CaptureHotkey.Parse("Ctrl+Shift+F9");
        Check(defaultKey.Name == "Print Screen" && defaultKey.VirtualKey == 0x2c && defaultKey.Modifiers == 0, "default preserves Print Screen");
        Check(CaptureHotkey.Parse("Win+Shift+S") == defaultKey && CaptureHotkey.Parse("F12") == defaultKey, "reserved and unsupported keys cannot register");
        Check(CaptureHotkey.Choices.Select(k => (k.Modifiers, k.VirtualKey)).Distinct().Count() == CaptureHotkey.Choices.Count, "unique allowlisted chords");
        Check(new Preferences { LauncherHotkey = "Ctrl+Shift+F9" }.Clone().LauncherHotkey == alternate.Name, "alternate preference cloned");
        Check(new Preferences { LauncherHotkey = "unsafe" }.Sanitize().LauncherHotkey == defaultKey.Name, "unsupported preference sanitized");
        Check(new Preferences { LauncherHotkey = "Win+Shift+S", ImageFormat = "jpg" }.Clone()
            is { LauncherHotkey: CaptureHotkey.Default, ImageFormat: "jpg" },
            "clone cannot carry an unsupported chord; unrelated preferences survive");

        string prefsPath = Path.Combine(Path.GetTempPath(), "snipit-shortcut-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(prefsPath, """{"SchemaVersion":1,"ImageFormat":"jpg"}""");
            Check(PrefsStore.Load(prefsPath, out var legacyWarning).LauncherHotkey == defaultKey.Name && legacyWarning is null,
                "legacy settings default to Print Screen");
            File.WriteAllText(prefsPath, """{"SchemaVersion":1,"ImageFormat":"jpg","LauncherHotkey":{"unexpected":true}}""");
            var malformed = PrefsStore.Load(prefsPath, out var malformedWarning);
            Check(malformedWarning is null && malformed.LauncherHotkey == defaultKey.Name && malformed.ImageFormat == "jpg",
                "malformed shortcut cannot discard unrelated settings");
            PrefsStore.Save(prefsPath, new Preferences { LauncherHotkey = alternate.Name, ImageFormat = "jpg" });
            var saved = PrefsStore.Load(prefsPath, out var savedWarning);
            Check(savedWarning is null && saved.LauncherHotkey == alternate.Name && saved.ImageFormat == "jpg", "alternate persists and other settings survive");
        }
        finally { File.Delete(prefsPath); }

        foreach (int? prior in new int?[] { null, 0, 1 })
        {
            var prefs = new Preferences();
            int? value = prior;
            bool recorded = false;
            PrintScreenRecovery.Prepare(prefs, () => value, v => { Check(recorded, "override write follows durable record"); value = v; },
                () => { recorded = prefs.PrintScreenPriorRecorded && prefs.PrintScreenSnippingPrior == (prior ?? -1); return recorded; });
            Check(value == 0 && prefs.PrintScreenPriorRecorded, $"stage Print Screen from {prior?.ToString() ?? "absent"}");
            Check(PrintScreenRecovery.Restore(prefs, v => value = v) && value == prior && !prefs.PrintScreenPriorRecorded,
                "failed registration can restore exact prior value");
        }
        var failedPrefs = new Preferences();
        bool written = false;
        try { PrintScreenRecovery.Prepare(failedPrefs, () => 1, _ => written = true, () => false); }
        catch (IOException) { }
        Check(!written && !failedPrefs.PrintScreenPriorRecorded, "persistence failure cannot disable Windows shortcut");
        // A synthetic Windows owner blocks default registration until the override is off.
        var retrySession = new HotkeySession();
        var retryPrefs = new Preferences();
        int? windowsSwitch = 1;
        int? RegisterDefault(int id, CaptureHotkey key) =>
            key == defaultKey && windowsSwitch != 0 ? 1409 : null;
        Check(retrySession.Bind(alternate, RegisterDefault, _ => true) is null, "alternate can bind with Windows Print Screen enabled");
        Check(retrySession.Bind(defaultKey, RegisterDefault, _ => true) == 1409, "registration before stage cannot reclaim default");
        PrintScreenRecovery.Prepare(retryPrefs, () => windowsSwitch, v => windowsSwitch = v, () => true);
        Check(retrySession.Bind(defaultKey, RegisterDefault, _ => true) is null, "staged override permits switching back to default");

        var session = new HotkeySession();
        var held = new Dictionary<int, CaptureHotkey>();
        bool blocked = false;
        bool rejectRelease = false;
        int? Register(int id, CaptureHotkey key)
        {
            if (blocked || held.ContainsKey(id)) return 1409;
            held.Add(id, key);
            return null;
        }
        bool Release(int id) => !(rejectRelease && id == session.ActiveId) && held.Remove(id);
        Check(session.Delivery == HotkeyDelivery.NotAttempted && !session.BeginTest(0), "no test without registration");
        blocked = true;
        Check(session.Bind(defaultKey, Register, Release) == 1409 && session.ActiveId is null && session.Delivery == HotkeyDelivery.RegistrationFailed, "startup conflict is actionable and distinct");
        blocked = false;
        Check(session.Bind(defaultKey, Register, Release) is null && held.Count == 1 && session.Delivery == HotkeyDelivery.Untested, "register retry is not delivery proof");
        Check(session.BeginTest(100) && !session.BeginTest(200), "one bounded test at a time");
        Check(session.Receive(250) && session.Delivery == HotkeyDelivery.Received, "own receipt is consumed, not a screenshot");
        Check(session.DiagnosticActive && session.Receive(251), "success result consumes another own notification without capture");
        session.CancelTest();
        Check(!session.DiagnosticActive && session.Delivery == HotkeyDelivery.Received && !session.Receive(252),
            "dismiss success resumes ordinary capture");
        Check(session.BeginTest(1000), "retest allowed");
        session.Tick(1000 + HotkeySession.TestDurationMs);
        Check(session.Delivery == HotkeyDelivery.TimedOut && session.Status.Contains("If you pressed it"), "timeout cannot prove key press or conflict");
        Check(session.DiagnosticActive && session.Receive(1000 + HotkeySession.TestDurationMs),
            "timer-first deadline race consumes notification without capture");
        session.CancelTest();
        Check(!session.DiagnosticActive && session.Delivery == HotkeyDelivery.TimedOut &&
            !session.Receive(1000 + HotkeySession.TestDurationMs + 1), "dismiss timeout resumes capture but retains diagnostic warning");
        session.BeginTest(9000);
        Check(session.Receive(9000 + HotkeySession.TestDurationMs) && session.Delivery == HotkeyDelivery.TimedOut,
            "message-first deadline race consumes notification, cannot become successful");
        session.Tick(9000 + HotkeySession.TestDurationMs);
        Check(session.DiagnosticActive && session.Delivery == HotkeyDelivery.TimedOut && session.Receive(17001),
            "message-first result still consumes later notifications");
        Check(session.BeginTest(17002), "retest from active timeout result");
        session.CancelTest();
        session.BeginTest(18000);
        session.CancelTest();
        Check(session.Delivery == HotkeyDelivery.Untested && !session.Receive(18001), "cancel clears test");
        blocked = true;
        Check(session.Bind(alternate, Register, Release) == 1409 && session.Choice == defaultKey && held.Count == 1, "conflict retains previous registration and choice");
        blocked = false;
        rejectRelease = true;
        Check(session.Bind(alternate, Register, Release) == -1 && session.Choice == defaultKey && held.Count == 1, "failed release rolls back candidate registration");
        rejectRelease = false;
        Check(session.Bind(alternate, Register, Release) is null && session.Choice == alternate && held.Count == 1 && held.Values.Single() == alternate, "successful swap owns exactly one binding");
        session.BeginTest(21000);
        rejectRelease = true;
        Check(!session.HandBack(Release) && session.ActiveId.HasValue && held.Count == 1 && session.Delivery == HotkeyDelivery.Untested, "failed hand-back retains binding and cancels test");
        rejectRelease = false;
        Check(session.HandBack(Release), "hand-back succeeds after retry");
        Check(held.Count == 0 && session.ActiveId is null && session.Delivery == HotkeyDelivery.HandedBack && !session.Receive(21001), "hand-back cancels test and removes binding");
        Check(session.Bind(defaultKey, Register, Release) is null, "register after hand-back");
        Check(session.Bind(alternate, Register, _ => false) == -2 && session.CleanupId.HasValue &&
            session.Delivery == HotkeyDelivery.CleanupRequired && held.Count == 2, "double release failure explicitly records two possibly held keys");
        Check(!session.BeginTest(22000) && session.Bind(alternate, Register, Release) == -2 && held.Count == 2,
            "no rebind or test while cleanup required");
        Check(session.HandBack(Release) && held.Count == 0 && session.CleanupId is null, "cleanup can release both known keys");
    }
}
