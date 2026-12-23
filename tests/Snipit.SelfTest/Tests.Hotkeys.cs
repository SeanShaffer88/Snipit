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
        Check(!session.Receive(251), "next press is ordinary capture");
        Check(session.BeginTest(1000), "retest allowed");
        session.Tick(1000 + HotkeySession.TestDurationMs);
        Check(session.Delivery == HotkeyDelivery.TimedOut && session.Status.Contains("If you pressed it"), "timeout cannot prove key press or conflict");
        session.BeginTest(9000);
        Check(session.Receive(9000 + HotkeySession.TestDurationMs) && session.Delivery == HotkeyDelivery.TimedOut, "late receipt in test is consumed, cannot become successful");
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
    }
}
