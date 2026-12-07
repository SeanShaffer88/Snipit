using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>
/// Text mode's region picker. It is the region picker's rubber-band (handles, move, resize,
/// snapping, loupe) with Text's own contract, which fixes the small-area failures:
/// <list type="bullet">
/// <item>a box too small to hold text is refused with a hint instead of being sent to OCR,
/// and the picker stays up so the box can simply be drawn again;</item>
/// <item>once the text picker starts, an OCR pass finds the words already on screen; the
/// drawn box is grown to whole lines before the capture, so a slightly small selection
/// still reads (the words are already known — this costs no extra wait);</item>
/// <item>the OCR pass is reused by the read itself, so the expensive work happens once.</item>
/// </list>
/// Shift+drag throws the staged box away and starts a new one, so a mistake never needs a
/// trip through the menu.
/// </summary>
internal sealed class TextRegionPicker : PickerBase
{
    private const int HandleTol = 8, SnapTol = 8, DragThreshold = 4;
    /// <summary>The smallest box worth reading; a click or a sliver never even reaches OCR.</summary>
    public const int MinTextWidth = 12, MinTextHeight = 8;

    private enum Drag { None, New, Move, Resize }

    private Drag _drag;
    private RegionHandle _handle;
    private RectPx _rect = RectPx.Empty, _startRect;
    private int _anchorX, _anchorY, _downX, _downY, _x, _y;
    private bool _dragMoved, _stageNewRegion;
    /// <summary>Why the last confirm did nothing, shown in the hint until the box changes.</summary>
    private string _refused = "";
    private List<int> _snapX = new(), _snapY = new();
    private RectPx _union;
    private Task<IReadOnlyList<OcrWord>>? _prescan;

    public TextRegionPicker(PickerContext ctx) : base(ctx) { }
    public override PickMode Mode => PickMode.Text;

    protected override void Enter()
    {
        _union = VirtualDesktop.Union(Ctx.Monitors);
        (_x, _y) = MonitorEnumerator.CursorPos();
        foreach (var w in WindowEnumerator.Snapshot())
        {
            _snapX.Add(w.Frame.X); _snapX.Add(w.Frame.Right);
            _snapY.Add(w.Frame.Y); _snapY.Add(w.Frame.Bottom);
        }

        Ctx.Overlays.Hud(null, 0, 0);
        Ctx.Overlays.Highlight(null);
        Ctx.Overlays.Dim(_ => false, null);
        Visuals();
    }

    protected override void Leave() { Ctx.Overlays.Loupe(null, RectPx.Empty, 0, 0); }

    /// <summary>
    /// Reads the words already on screen once per session, from the monitor the box is being
    /// drawn on, so the box can be grown to whole lines on release. It runs on a worker thread
    /// and starts on the first press, so it has the length of the drag to finish and never
    /// delays the picking; a failure is simply "no words", and the box is read as drawn.
    /// Skipped when the overlays are not excluded from capture: the prescan would read the
    /// dimmer instead of the screen.
    /// </summary>
    private void StartPrescan(int x, int y)
    {
        if (_prescan is not null || !Ctx.Overlays.AllExcludedFromCapture) return;
        var monitor = VirtualDesktop.MonitorAt(Ctx.Monitors, x, y);
        var area = (monitor?.Bounds ?? _union).Intersect(_union);
        if (area.IsEmpty) return;
        var monitors = Ctx.Monitors;
        _prescan = Task.Run<IReadOnlyList<OcrWord>>(() =>
        {
            try
            {
                var cap = CaptureEngine.Capture(area, monitors, 0xFF000000u);
                var (words, _) = OcrService.RecognizeWordsAsync(cap.Image).GetAwaiter().GetResult();
                return words is null ? Array.Empty<OcrWord>() : TextRegion.ToScreenSpace(words, cap.Rect);
            }
            catch (Exception ex)
            {
                Log.Warn("Text mode could not prescan the screen: " + ex.Message);
                return Array.Empty<OcrWord>();
            }
        });
    }

    protected override void RefreshHint()
    {
        if (_drag == Drag.None && !_rect.IsEmpty)
        {
            string note = _rect.Width < MinTextWidth || _rect.Height < MinTextHeight
                ? $"  Too small to read — make it at least {MinTextWidth}×{MinTextHeight} px."
                : _refused.Length > 0 ? "  " + _refused : "";
            Ctx.Overlays.HintAt($"Text · {_rect.Width} × {_rect.Height} px{note} · [Enter] read · drag a handle to adjust · [Shift]+drag to start again · [Esc] back", _x, _y);
            return;
        }
        Ctx.Overlays.HintAt(
            $"Text · drag a box around the text (whole words read best) · it grows to the lines you touch · [Esc] back",
            _x, _y);
    }

    private void Visuals()
    {
        if (_rect.IsEmpty)
        {
            Ctx.Overlays.Dim(_ => false, null);
            Ctx.Overlays.Highlight(null);
            Ctx.Overlays.Adorn(null, false, null);
        }
        else
        {
            Ctx.Overlays.Dim(_ => true, _rect);
            Ctx.Overlays.Highlight(_rect);
            Ctx.Overlays.Adorn(_rect, _drag != Drag.New, $"{_rect.Width} × {_rect.Height}");
        }
        RefreshHint();
    }

    protected override void OnMove(int x, int y)
    {
        _x = x; _y = y;
        if (_drag == Drag.None) return;
        UpdateDrag(x, y);
        Visuals();
    }

    private void UpdateDrag(int x, int y)
    {
        _dragMoved |= Math.Abs((long)x - _downX) >= DragThreshold || Math.Abs((long)y - _downY) >= DragThreshold;
        if (!_dragMoved && _drag != Drag.New) return;
        switch (_drag)
        {
            case Drag.New:
                _rect = RectPx.FromCorners(_anchorX, _anchorY, SnapX(x), SnapY(y)).Intersect(_union);
                _refused = "";
                break;
            case Drag.Move:
                _rect = RegionGeometry.Move(_startRect, x - _downX, y - _downY, _union);
                break;
            case Drag.Resize:
                _rect = RegionGeometry.Resize(_startRect, _handle, SnapX(x), SnapY(y)).Intersect(_union);
                break;
        }
    }

    private int SnapX(int v) => RegionGeometry.Snap(v, _snapX, SnapTol);
    private int SnapY(int v) => RegionGeometry.Snap(v, _snapY, SnapTol);

    protected override bool OnLeftDown(int x, int y)
    {
        StartPrescan(x, y);
        _dragMoved = false;
        _downX = x; _downY = y; _startRect = _rect;
        var h = RegionGeometry.HitTest(_rect, x, y, HandleTol);
        if (h == RegionHandle.None)
        {
            _drag = Drag.New;
            _stageNewRegion = ShiftDown();
            _anchorX = SnapX(x); _anchorY = SnapY(y);
            _rect = RectPx.Empty;
        }
        else if (h == RegionHandle.Body) _drag = Drag.Move;
        else { _drag = Drag.Resize; _handle = h; }
        Visuals();
        return true;
    }

    protected override bool OnLeftUp(int x, int y)
    {
        if (_drag == Drag.None) return true;
        _x = x; _y = y;
        UpdateDrag(x, y);
        var drag = _drag;
        _drag = Drag.None;

        if (drag == Drag.New)
        {
            // A click (no movement) is nothing to read. A real but too-small box stays on
            // screen with its handles and a hint, instead of silently vanishing.
            if (!_dragMoved) _rect = RectPx.Empty;
            else if (!Usable(_rect)) { Visuals(); return true; }
            else if (!_stageNewRegion) { ConfirmReading(); return true; }   // release reads straight away
        }
        else if (!_dragMoved)
        {
            _rect = _startRect;
            // A plain click inside the box reads it (Snipping-Tool behaviour).
            if (drag == Drag.Move && _startRect.Contains(x, y) && Usable(_rect)) { ConfirmReading(); return true; }
        }
        Visuals();
        return true;
    }

    /// <summary>Whether a drawn box could hold text at all.</summary>
    private static bool Usable(RectPx r) => !r.IsEmpty && r.Width >= MinTextWidth && r.Height >= MinTextHeight;

    protected override bool HandleKey(int vk)
    {
        if (vk == VkEnter) { if (_drag == Drag.None && Usable(_rect)) ConfirmReading(); else Visuals(); return true; }
        if (vk == 0x08) { if (_drag == Drag.None) { _rect = RectPx.Empty; Visuals(); } return true; }   // Backspace clears
        if (vk == 0x41) { if (_drag == Drag.None && Usable(_rect)) { _rect = _union; Visuals(); } return true; } // [A] all of it
        return base.HandleKey(vk);
    }

    /// <summary>
    /// Reads the staged box. The screen's words (already read) grow the box to whole lines,
    /// and a box too small to hold text is refused in place instead of failing after the capture.
    /// </summary>
    private void ConfirmReading()
    {
        if (!Usable(_rect)) { Visuals(); return; }
        var drawn = _rect;
        var words = PrescanWords();
        var fit = TextRegion.Fit(drawn, words, _union);
        if (TextRead.TooSmall(fit) || !Usable(fit))
        {
            _refused = "Too small to read — drag a bigger box.";
            Visuals();
            return;
        }
        _refused = "";
        Finish(PickOutcome.Picked(new PickResult(fit, new CaptureMeta("Text"), Words: words)));
    }

    private IReadOnlyList<OcrWord> PrescanWords()
    {
        if (_prescan is null) return Array.Empty<OcrWord>();
        try
        {
            // The prescan started on the press; by release it has had the whole drag (seconds,
            // typically) to finish. A short wait bounds a cold engine without making the user
            // wait for a failure — on timeout the box is simply read exactly as drawn.
            if (!_prescan.Wait(TimeSpan.FromMilliseconds(750)))
            {
                Log.Warn("Text mode: the screen prescan is still running; reading the drawn box exactly.");
                return Array.Empty<OcrWord>();
            }
            return _prescan.Result;
        }
        catch (Exception ex) { Log.Warn("Text mode prescan failed: " + ex.Message); }
        return Array.Empty<OcrWord>();
    }
}
