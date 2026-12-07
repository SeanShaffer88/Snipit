using System.Windows.Automation;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// Remembers the element under the cursor per window handle, so moving the pointer back over
/// a window costs one user32 hit-test instead of another cross-process UI Automation walk
/// (UIA calls take milliseconds and are the slowest thing in the element picker).
/// </summary>
/// <remarks>
/// An entry is only reused while the pointer is inside the element's last rectangle and the
/// window has not moved: a stale rectangle would highlight the wrong thing. Anything that
/// changes the screen (a scroll, a dialog) is covered by the same rule — the pointer leaves the
/// old rectangle, or the window frame no longer matches. The cache is a small fixed-size map;
/// it lives for one pick, so it cannot leak between captures.
/// </remarks>
internal sealed class UiaHoverCache
{
    /// <summary>How far a window may move before its remembered rectangle is distrusted.</summary>
    public const int MoveTolerance = 4;

    /// <summary>What one window's last hover found: its rectangle, the element, and the snapshot the UI shows.</summary>
    public sealed record Entry(IntPtr Hwnd, RectPx WindowFrame, RectPx ElementRect, UiaSnapshot Snapshot)
    {
        /// <summary>The live element the UIA walk ended on (what scrolling capture and the path need).</summary>
        public AutomationElement? Element { get; init; }
    }

    private readonly Dictionary<IntPtr, Entry> _byWindow = new();
    private readonly int _capacity;

    public UiaHoverCache(int capacity = 12) => _capacity = Math.Max(1, capacity);

    public int Count => _byWindow.Count;

    /// <summary>
    /// Hits and misses, for the diagnostics line. A hit is a hover answered without any UI
    /// Automation call; a miss means the walk ran (or the pointer left the remembered rectangle).
    /// </summary>
    public long Hits { get; private set; }
    public long Misses { get; private set; }

    /// <summary>
    /// The remembered element for a point, when one can be trusted: same window handle, the
    /// window has not moved, and the point is still inside the element's rectangle.
    /// </summary>
    public Entry? TryGetEntry(IntPtr hwnd, RectPx windowFrame, int x, int y)
    {
        if (hwnd == IntPtr.Zero || !_byWindow.TryGetValue(hwnd, out var entry))
        {
            Misses++;
            return null;
        }
        bool moved = Math.Abs(entry.WindowFrame.X - windowFrame.X) > MoveTolerance
                     || Math.Abs(entry.WindowFrame.Y - windowFrame.Y) > MoveTolerance
                     || Math.Abs(entry.WindowFrame.Width - windowFrame.Width) > MoveTolerance
                     || Math.Abs(entry.WindowFrame.Height - windowFrame.Height) > MoveTolerance;
        if (moved || !entry.ElementRect.Contains(x, y))
        {
            _byWindow.Remove(hwnd);
            Misses++;
            return null;
        }
        Hits++;
        return entry;
    }

    /// <summary>Stores what a UIA walk found for a window and drops the oldest entry when full.</summary>
    public void Remember(IntPtr hwnd, RectPx windowFrame, UiaSnapshot snapshot, AutomationElement? element)
    {
        if (hwnd == IntPtr.Zero || snapshot.Rect.IsEmpty) return;
        if (!_byWindow.ContainsKey(hwnd) && _byWindow.Count >= _capacity)
        {
            // The map is tiny; dropping the first entry keeps insertion cheap and bounded. The
            // workflow (hover a few windows in turn) never needs a stricter policy.
            var oldest = _byWindow.Keys.First();
            _byWindow.Remove(oldest);
        }
        _byWindow[hwnd] = new Entry(hwnd, windowFrame, snapshot.Rect, snapshot) { Element = element };
    }

    /// <summary>Forgets everything (a new pick must not trust the previous one).</summary>
    public void Clear()
    {
        _byWindow.Clear();
        Hits = 0;
        Misses = 0;
    }

    /// <summary>A one-line summary for the log: how much UIA work the cache saved.</summary>
    public string Describe() => $"uia cache: {Hits} hit(s), {Misses} miss(es), {_byWindow.Count} window(s) remembered";
}
