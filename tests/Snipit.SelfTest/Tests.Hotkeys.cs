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
        session.BeginTest(18100);
        session.InterruptTest(18101);
        Check(session.Delivery == HotkeyDelivery.Interrupted && session.DiagnosticActive &&
            session.Status.Contains("not proof") && session.Receive(18102) && session.Delivery == HotkeyDelivery.Interrupted,
            "focus-first interruption stays distinct and consumes a subsequently queued own message");
        session.CancelTest();
        Check(!session.DiagnosticActive && session.Delivery == HotkeyDelivery.Interrupted && !session.Receive(18103),
            "finish interrupted test retains result and resumes capture");
        session.BeginTest(18200);
        Check(session.Receive(18201), "message-first focus test receives");
        session.InterruptTest(18202);
        Check(session.Delivery == HotkeyDelivery.Received && session.DiagnosticActive,
            "focus loss after a received result cannot erase it");
        session.CancelTest();
        session.BeginTest(18300);
        session.InterruptTest(18300 + HotkeySession.TestDurationMs);
        Check(session.Delivery == HotkeyDelivery.TimedOut && session.DiagnosticActive,
            "focus event arriving at the deadline is an honest timeout");
        session.CancelTest();
        session.BeginTest(26400);
        session.CancelByUser();
        Check(session.Delivery == HotkeyDelivery.Cancelled && session.DiagnosticActive && session.Receive(26401),
            "explicit cancellation is distinct and suppresses late capture until finish");
        session.CancelTest();
        Check(session.Delivery == HotkeyDelivery.Cancelled && !session.Receive(26402) && session.ActiveId.HasValue &&
            held.Count == 1 && session.Choice == defaultKey, "finish cancellation preserves the previous working shortcut");
        blocked = true;
        Check(session.Bind(alternate, Register, Release) == 1409 && session.Choice == defaultKey && held.Count == 1, "conflict retains previous registration and choice");
        blocked = false;
        rejectRelease = true;
        Check(session.Bind(alternate, Register, Release) == -1 && session.Choice == defaultKey && held.Count == 1, "failed release rolls back candidate registration");
        rejectRelease = false;
        Check(session.Bind(alternate, Register, Release) is null && session.Choice == alternate && held.Count == 1 && held.Values.Single() == alternate, "successful swap owns exactly one binding");
        session.BeginTest(27000);
        rejectRelease = true;
        Check(!session.HandBack(Release) && session.ActiveId.HasValue && held.Count == 1 && session.Delivery == HotkeyDelivery.Untested, "failed hand-back retains binding and cancels test");
        rejectRelease = false;
        Check(session.HandBack(Release), "hand-back succeeds after retry");
        Check(held.Count == 0 && session.ActiveId is null && session.Delivery == HotkeyDelivery.HandedBack && !session.Receive(27001), "hand-back cancels test and removes binding");
        Check(session.Bind(defaultKey, Register, Release) is null, "register after hand-back");
        Check(session.Bind(alternate, Register, _ => false) == -2 && session.CleanupId.HasValue &&
            session.Delivery == HotkeyDelivery.CleanupRequired && held.Count == 2, "double release failure explicitly records two possibly held keys");
        Check(!session.BeginTest(28000) && session.Bind(alternate, Register, Release) == -2 && held.Count == 2,
            "no rebind or test while cleanup required");
        Check(session.HandBack(Release) && held.Count == 0 && session.CleanupId is null, "cleanup can release both known keys");

        Check(HotkeySession.ReleaseConfirmed(true, 0) && HotkeySession.ReleaseConfirmed(false, 1419) &&
            !HotkeySession.ReleaseConfirmed(false, 0) && !HotkeySession.ReleaseConfirmed(false, 5) &&
            !HotkeySession.ReleaseConfirmed(false, 1409), "only successful release or exact 1419 confirms owned ID gone");

        var actualRetry = new HotkeySession();
        var simulatedNative = new Dictionary<int, CaptureHotkey>();
        var calls = new List<string>();
        bool rejectRegistration = false;
        int? NativeRegister(int id, CaptureHotkey key)
        {
            calls.Add($"register:{id}:{key.Name}");
            if (rejectRegistration || simulatedNative.Count != 0) return 1409;
            simulatedNative.Add(id, key);
            return null;
        }
        bool NativeRelease(int id)
        {
            calls.Add($"release:{id}");
            return HotkeySession.ReleaseConfirmed(simulatedNative.Remove(id), 1419);
        }
        actualRetry.Bind(defaultKey, NativeRegister, NativeRelease);
        actualRetry.BeginTest(0);
        actualRetry.Tick(HotkeySession.TestDurationMs);
        int initialId = actualRetry.ActiveId!.Value;
        calls.Clear();
        Check(actualRetry.Bind(defaultKey, NativeRegister, NativeRelease) is null && calls.Count == 0,
            "ordinary unchanged Bind makes no native calls");
        actualRetry.BeginTest(9000);
        Check(actualRetry.Retry(defaultKey, NativeRegister, NativeRelease) == -1 && calls.Count == 0 &&
            actualRetry.DiagnosticActive, "retry during active test is refused without clearing capture suppression");
        actualRetry.Tick(9000 + HotkeySession.TestDurationMs);
        Check(actualRetry.Retry(defaultKey, NativeRegister, NativeRelease) is null &&
            calls.SequenceEqual(new[] { $"release:{initialId}", $"register:{3-initialId}:{defaultKey.Name}" }) &&
            actualRetry.ActiveId == 3-initialId && actualRetry.Choice == defaultKey &&
            actualRetry.Delivery == HotkeyDelivery.Untested && simulatedNative.Count == 1,
            "explicit timeout retry releases same chord before registering a different ID");
        Check(actualRetry.DiagnosticActive && actualRetry.Receive(17001) &&
            actualRetry.Delivery == HotkeyDelivery.Untested, "late retry result remains consumed without reporting successful test");
        Check(actualRetry.BeginTest(17002) && actualRetry.Receive(17003) &&
            actualRetry.Delivery == HotkeyDelivery.Received, "fresh test proves new delivery alone");
        // Simulate the acknowledged ID disappearing from the OS, then a failed
        // registration after release. The selected preference is not an active ID.
        simulatedNative.Remove(actualRetry.ActiveId!.Value);
        rejectRegistration = true;
        Check(actualRetry.Retry(defaultKey, NativeRegister, NativeRelease) == 1409 &&
            actualRetry.ActiveId is null && actualRetry.CleanupId is null && actualRetry.Choice == defaultKey &&
            actualRetry.Delivery == HotkeyDelivery.RegistrationFailed && actualRetry.DiagnosticActive,
            "1419 confirms disappeared ID, failed retry has no stale active registration");
        var ownedRecovery = new Preferences();
        int? previousWindows = 1;
        PrintScreenRecovery.Prepare(ownedRecovery, () => previousWindows, v => previousWindows = v, () => true);
        Check(actualRetry.ActiveId is null && actualRetry.CleanupId is null &&
            PrintScreenRecovery.Restore(ownedRecovery, v => previousWindows = v) &&
            previousWindows == 1 && !ownedRecovery.PrintScreenPriorRecorded,
            "confirmed lost registration permits restoring exact previous Windows value");
        rejectRegistration = false;
        Check(actualRetry.Retry(defaultKey, NativeRegister, NativeRelease) is null &&
            actualRetry.DiagnosticActive && actualRetry.Receive(17004), "no-active retry also preserves diagnostic suppression");
        Check(actualRetry.HandBack(NativeRelease), "hand-back clears new default before alternate");
        Check(actualRetry.Bind(alternate, NativeRegister, NativeRelease) is null, "alternate remains selectable");
        actualRetry.BeginTest(20000);
        actualRetry.Tick(28000);
        Check(actualRetry.Retry(alternate, NativeRegister, NativeRelease) is null &&
            actualRetry.Choice == alternate && simulatedNative.Values.Single() == alternate &&
            actualRetry.DiagnosticActive, "retry retains selected alternate and suppression");
        int uncertain = actualRetry.ActiveId!.Value;
        calls.Clear();
        Check(actualRetry.Retry(alternate, NativeRegister, _ => HotkeySession.ReleaseConfirmed(false, 5)) == -2 &&
            calls.Count == 0 && actualRetry.ActiveId is null && actualRetry.CleanupId == uncertain &&
            actualRetry.Delivery == HotkeyDelivery.CleanupRequired && !actualRetry.BeginTest(28001),
            "unknown unregister failure stops dispatch, tracks uncertain ID, requires cleanup");
        Check(actualRetry.Retry(alternate, NativeRegister, NativeRelease) == -2 &&
            actualRetry.HandBack(NativeRelease) && simulatedNative.Count == 0 &&
            actualRetry.CleanupId is null, "no retry until uncertain registration cleaned up");
    }
}
