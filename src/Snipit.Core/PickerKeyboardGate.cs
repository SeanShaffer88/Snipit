namespace Snipit.Core;

/// <summary>Picker keyboard ownership across a physical press, repeats, and release.
/// The registered capture shortcut alone bypasses the bare-key picker handler so
/// Windows can deliver its WM_HOTKEY to the existing command owner.</summary>
public sealed class PickerKeyboardGate
{
    // RegisterHotKey modifier bits: Alt, Ctrl and Win bypass all picker handlers.
    // Shift alone is intentionally not a general exemption.
    private const uint SystemChord = 0x0001 | 0x0002 | 0x0008;
    private readonly HashSet<int> _swallowed = new();
    private readonly HashSet<int> _passed = new();

    public bool Down(int vk, uint modifiers, CaptureHotkey? owned, Func<int, bool>? picker, bool injected = false)
    {
        if (injected || _passed.Contains(vk)) return false;
        bool isOwnedChord = owned is not null && owned.VirtualKey == (uint)vk && owned.Modifiers == modifiers;
        bool mayPick = (modifiers & SystemChord) == 0 && !isOwnedChord;
        if (_swallowed.Contains(vk))
        {
            // Preserve ordinary picker autorepeat without changing ownership on a
            // repeated down (e.g. if Shift was released while Print Screen was held).
            if (mayPick) picker?.Invoke(vk);
            return true;
        }
        if (mayPick && picker?.Invoke(vk) == true)
        {
            _swallowed.Add(vk);
            return true;
        }
        _passed.Add(vk);
        return false;
    }

    public bool Up(int vk, bool injected = false)
    {
        if (injected) return false;
        _passed.Remove(vk);
        return _swallowed.Remove(vk);
    }

    public void Clear()
    {
        _swallowed.Clear();
        _passed.Clear();
    }
}
