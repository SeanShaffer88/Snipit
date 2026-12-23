using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snipit.Core;

/// <summary>One launcher shortcut at a time. Choices are intentionally limited to chords
/// that do not use the Windows key, F12, Ctrl+Alt (AltGr), or bare typing keys.</summary>
public sealed record CaptureHotkey(string Name, uint Modifiers, uint VirtualKey)
{
    public const string Default = "Print Screen";
    public static IReadOnlyList<CaptureHotkey> Choices { get; } = Array.AsReadOnly(new[]
    {
        new CaptureHotkey(Default, 0, 0x2C),
        new CaptureHotkey("Ctrl+Shift+F8", 0x0002 | 0x0004, 0x77),
        new CaptureHotkey("Ctrl+Shift+F9", 0x0002 | 0x0004, 0x78),
        new CaptureHotkey("Ctrl+Shift+F10", 0x0002 | 0x0004, 0x79),
        new CaptureHotkey("Ctrl+Shift+F11", 0x0002 | 0x0004, 0x7A),
    });

    public static CaptureHotkey Parse(string? value) =>
        Choices.FirstOrDefault(c => c.Name == value) ?? Choices[0];
}

public enum HotkeyDelivery { NotAttempted, RegistrationFailed, Untested, Testing, Received, TimedOut, HandedBack, CleanupRequired }

/// <summary>Pure state machine. Registration errors are distinct from a missing delivery;
/// the latter cannot establish whether the key was pressed or identify another app.</summary>
public sealed class HotkeySession
{
    public const long TestDurationMs = 8000;
    private long _deadline;
    public CaptureHotkey Choice { get; private set; } = CaptureHotkey.Parse(null);
    public HotkeyDelivery Delivery { get; private set; }
    public int? RegistrationError { get; private set; }
    public int? ActiveId { get; private set; }
    public int? CleanupId { get; private set; }
    // The focused diagnostic scope stays active after the bounded receipt window.
    // A result is never an implicit authorization to take a screenshot.
    public bool DiagnosticActive { get; private set; }

    // Reserve two IDs so the old binding remains registered until a replacement succeeds.
    // Failed replacements do not update the active choice or test result.
    public int? Bind(CaptureHotkey choice, Func<int, CaptureHotkey, int?> register, Func<int, bool> unregister)
    {
        if (CleanupId.HasValue) return -2;
        CancelTest();
        if (ActiveId.HasValue && Choice == choice) return null;
        int id = ActiveId == 1 ? 2 : 1;
        int? error = register(id, choice);
        if (error.HasValue)
        {
            if (!ActiveId.HasValue)
            {
                Choice = choice;
                RegistrationError = error;
                Delivery = HotkeyDelivery.RegistrationFailed;
            }
            return error;
        }
        if (ActiveId is int previous && !unregister(previous))
        {
            // If rollback also fails, both registrations may still be held. Do not
            // dispatch either or report that a single binding was preserved.
            if (!unregister(id))
            {
                CleanupId = id;
                Delivery = HotkeyDelivery.CleanupRequired;
                return -2;
            }
            return -1;
        }
        ActiveId = id;
        Choice = choice;
        RegistrationError = null;
        Delivery = HotkeyDelivery.Untested;
        return null;
    }

    public bool BeginTest(long now)
    {
        if (CleanupId.HasValue || !ActiveId.HasValue || Delivery == HotkeyDelivery.Testing) return false;
        DiagnosticActive = true;
        _deadline = now + TestDurationMs;
        Delivery = HotkeyDelivery.Testing;
        return true;
    }

    public void Tick(long now)
    {
        if (Delivery == HotkeyDelivery.Testing && now >= _deadline)
            Delivery = HotkeyDelivery.TimedOut;
    }

    public void CancelTest()
    {
        DiagnosticActive = false;
        if (Delivery == HotkeyDelivery.Testing) Delivery = HotkeyDelivery.Untested;
    }

    // The caller compares the actual WM_HOTKEY id and chord first. Never monitor other keys.
    public bool Receive(long now)
    {
        if (!DiagnosticActive) return false;
        Tick(now);
        if (Delivery == HotkeyDelivery.Testing) Delivery = HotkeyDelivery.Received;
        // Consume late/duplicate notifications while the diagnostic result is visible,
        // even when the dispatcher timer already reported timeout.
        return true;
    }

    public bool HandBack(Func<int, bool> unregister)
    {
        CancelTest();
        if (CleanupId is int extra)
        {
            if (!unregister(extra)) return false;
            CleanupId = null;
            Delivery = HotkeyDelivery.Untested;
        }
        if (ActiveId is int id && !unregister(id)) return false;
        ActiveId = null;
        RegistrationError = null;
        Delivery = HotkeyDelivery.HandedBack;
        return true;
    }

    public string Status => Delivery switch
    {
        HotkeyDelivery.RegistrationFailed => RegistrationError == 1409
            ? $"{Choice.Name} is already registered by another program. Choose another shortcut or use tray Capture."
            : $"Windows could not register {Choice.Name} (error {RegistrationError}). Choose another shortcut or use tray Capture.",
        HotkeyDelivery.Untested => $"{Choice.Name} registered. Delivery has not been tested.",
        HotkeyDelivery.Testing => $"Press {Choice.Name} now (8 seconds). No capture will be taken.",
        HotkeyDelivery.Received => $"{Choice.Name} reached Snipit in the test.",
        HotkeyDelivery.TimedOut => $"Snipit did not receive {Choice.Name}. If you pressed it, Windows or another app may be intercepting it. Try again or choose another shortcut.",
        HotkeyDelivery.CleanupRequired => "Windows could not release the rejected shortcut. Both keys may still be reserved. Restart Snipit to release them; use tray Capture until then.",
        HotkeyDelivery.HandedBack => "Shortcut released for this session. Use tray Capture or register it again.",
        _ => "Shortcut registration has not been attempted.",
    };
}

/// <summary>Transactional recovery record for Snipit's existing Windows Print Screen override.</summary>
public static class PrintScreenRecovery
{
    public static void Prepare(Preferences prefs, Func<int?> read, Action<int?> write, Func<bool> persist)
    {
        if (!prefs.PrintScreenPriorRecorded)
        {
            prefs.PrintScreenSnippingPrior = read() ?? -1;
            prefs.PrintScreenPriorRecorded = true;
            try
            {
                if (!persist()) throw new IOException("Could not persist the Print Screen recovery record.");
            }
            catch
            {
                prefs.PrintScreenPriorRecorded = false;
                prefs.PrintScreenSnippingPrior = -1;
                throw;
            }
        }
        write(0);
    }

    // The record remains intact if restoring the actual Windows value throws.
    public static bool Restore(Preferences prefs, Action<int?> write)
    {
        if (!prefs.PrintScreenPriorRecorded) return false;
        write(prefs.PrintScreenSnippingPrior < 0 ? null : prefs.PrintScreenSnippingPrior);
        prefs.PrintScreenPriorRecorded = false;
        prefs.PrintScreenSnippingPrior = -1;
        return true;
    }
}

internal sealed class CaptureHotkeyConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return CaptureHotkey.Parse(reader.GetString()).Name;
        reader.Skip();
        return CaptureHotkey.Default;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(CaptureHotkey.Parse(value).Name);
}
