using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    internal static void PickerKeyboard()
    {
        Area("Capture shortcut arbitration");
        var session = new HotkeySession();
        var key = CaptureHotkey.Parse(null);
        var alternate = CaptureHotkey.Parse("Ctrl+Shift+F9");
        var gate = new PickerKeyboardGate();
        int calls = 0;
        bool Swallow(int _) { calls++; return true; }
        bool Pass(int _) { calls++; return false; }

        Check(session.OwnedChoice is null, "no candidate before registration");
        Check(gate.Down((int)key.VirtualKey, 0, session.OwnedChoice, Swallow) &&
            gate.Up((int)key.VirtualKey) && calls == 1, "unregistered Print Screen remains picker-owned");
        Check(session.Bind(key, (_, _) => 1409, _ => true) == 1409 && session.OwnedChoice is null,
            "failed registration cannot exempt the picker key");
        Check(session.Bind(key, (_, _) => null, _ => true) is null && session.OwnedChoice == key, "registered bare chord owns delivery");
        calls = 0;
        Check(!gate.Down((int)key.VirtualKey, 0, session.OwnedChoice, Swallow) && calls == 0,
            "physical owned bare hotkey bypasses picker for WM_HOTKEY");
        Check(!gate.Down((int)key.VirtualKey, 4, session.OwnedChoice, Swallow) &&
            !gate.Up((int)key.VirtualKey) && calls == 0,
            "passed physical down retains pairing when modifiers change on repeat and release");
        Check(gate.Down((int)key.VirtualKey, 4, session.OwnedChoice, Swallow) &&
            gate.Down((int)key.VirtualKey, 0, session.OwnedChoice, Swallow) &&
            gate.Up((int)key.VirtualKey) && calls == 1,
            "Shift+Print Screen is not owned; releasing Shift while held cannot steal the press");
        Check(!gate.Down((int)key.VirtualKey, 0, session.OwnedChoice, Swallow, injected: true) &&
            !gate.Up((int)key.VirtualKey, injected: true) && calls == 1,
            "injected input cannot activate picker or claim key-up");
        Check(gate.Down(0x52, 0, session.OwnedChoice, Swallow) &&
            !gate.Up(0x52, injected: true) && gate.Up(0x52), "injected up cannot clear physical swallowed down");

        Check(session.Bind(alternate, (_, _) => 1409, _ => true) == 1409 && session.OwnedChoice == key,
            "failed replacement still exempts only prior working chord");
        Check(session.Bind(alternate, (_, _) => null, _ => true) is null && session.OwnedChoice == alternate,
            "alternate registration replaces the exact owned key");
        calls = 0;
        Check(!gate.Down((int)alternate.VirtualKey, alternate.Modifiers, session.OwnedChoice, Swallow) &&
            !gate.Up((int)alternate.VirtualKey) && calls == 0, "owned Ctrl+Shift+F9 passes both events");
        Check(gate.Down((int)alternate.VirtualKey, 0, session.OwnedChoice, Swallow) &&
            gate.Up((int)alternate.VirtualKey) &&
            gate.Down((int)key.VirtualKey, 0, session.OwnedChoice, Swallow) && gate.Up((int)key.VirtualKey) && calls == 2,
            "bare F9 and former Print Screen remain picker-owned");
        Check(!gate.Down(0x52, 2, session.OwnedChoice, Swallow) && !gate.Up(0x52) && calls == 2,
            "other Ctrl chord still passes to system");
        Check(!gate.Down(0x10, 0, session.OwnedChoice, Pass) && !gate.Up(0x10) && calls == 3,
            "bare modifier remains governed by picker pass-through");
        Check(gate.Down(0x1b, 0, session.OwnedChoice, Swallow) &&
            gate.Down(0x1b, 0, session.OwnedChoice, Swallow) && gate.Up(0x1b) && calls == 5,
            "ordinary claimed Escape repeats and release remain unchanged");
        Check(session.Bind(key, (_, _) => null, _ => false) == -2 && session.OwnedChoice is null,
            "uncertain double registration disables exemption");
        Check(session.HandBack(_ => true) && session.OwnedChoice is null,
            "hand-back clears owned chord");
        Check(gate.Down((int)key.VirtualKey, 0, session.OwnedChoice, Swallow) &&
            gate.Up((int)key.VirtualKey), "released Print Screen is again picker-owned");
        gate.Down(0x52, 0, null, Swallow);
        gate.Clear();
        Check(!gate.Up(0x52), "disposing clears held-key state");

        // Real shortcut families retain the original system-routing decision even
        // if their modifier is released before an autorepeat or physical key-up.
        foreach (var (mask, label) in new[] { (1u, "Alt"), (2u, "Ctrl"), (8u, "Win"), (3u, "AltGr Ctrl+Alt") })
        {
            calls = 0;
            Check(!gate.Down(0x52, mask, null, Swallow) &&
                !gate.Down(0x52, 0, null, Swallow) &&
                !gate.Up(0x52) && calls == 0, $"{label} passthrough pairs repeats and release");
            Check(gate.Down(0x52, 0, null, Swallow) && gate.Up(0x52) && calls == 1,
                $"fresh bare key after {label} remains picker-owned");
        }

        var changing = new HotkeySession();
        Check(changing.Bind(key, (_, _) => null, _ => true) is null &&
            changing.Bind(alternate, (_, _) => 1409, _ => true) == 1409,
            "working registration survives failed replacement");
        calls = 0;
        Check(!gate.Down((int)key.VirtualKey, 0, changing.OwnedChoice, Swallow) && calls == 0,
            "actual failed rebind still passes previously owned physical hotkey");
        Check(changing.Bind(alternate, (_, _) => null, _ => true) is null &&
            !gate.Down((int)key.VirtualKey, 0, changing.OwnedChoice, Swallow) &&
            !gate.Up((int)key.VirtualKey) && calls == 0,
            "successful rebind during held hotkey does not steal repeat or release");
        Check(gate.Down((int)key.VirtualKey, 0, changing.OwnedChoice, Swallow) &&
            gate.Up((int)key.VirtualKey) && calls == 1,
            "fresh press of old hotkey after successful rebind is not exempt");
        Check(changing.Bind(key, (_, _) => null, _ => true) is null && changing.BeginTest(0),
            "owned bare hotkey can enter diagnostic mode");
        calls = 0;
        Check(!gate.Down((int)key.VirtualKey, 0, changing.OwnedChoice, Swallow) &&
            !gate.Up((int)key.VirtualKey) && calls == 0 &&
            changing.Receive(1) && changing.Delivery == HotkeyDelivery.Received,
            "registered diagnostic passes physical key to receipt owner, not picker");
        Check(changing.Receive(2), "diagnostic remains receipt-only until deliberate dismissal");
    }
}
