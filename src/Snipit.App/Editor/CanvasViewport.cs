using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Snipit;

/// <summary>
/// View state of the capture canvas: zoom, pan and the scroll bars that drive them, in one
/// place so the editor window only routes input. The arithmetic on zoom lives in Core
/// (<see cref="Snipit.Core.ZoomPlan"/>); this owns the WPF side.
/// </summary>
/// <remarks>
/// The stage (image + annotation layer) is laid out at device-independent size — image pixels
/// ÷ the display's scale — and zoom scales that stage. The annotation layer inside it is laid
/// out at full image size and scaled down by the same display factor, so a point in the
/// layer's own coordinates is already an image pixel.
/// </remarks>
internal sealed class CanvasViewport
{
    private readonly ScrollViewer _scroll;
    private readonly FrameworkElement _stage;
    private readonly ScaleTransform _scale = new(1, 1);
    private double _zoom = 1;

    /// <summary>Physical pixels per device-independent unit (the window's DPI scale).</summary>
    public double DisplayScale { get; private set; } = 1;

    public int ImageWidth { get; private set; } = 1;
    public int ImageHeight { get; private set; } = 1;

    public CanvasViewport(ScrollViewer scroll, FrameworkElement stage)
    {
        _scroll = scroll;
        _stage = stage;
        _stage.LayoutTransform = _scale;
    }

    /// <summary>The current zoom factor (1 = one device-independent unit per stage unit).</summary>
    public double Zoom => _zoom;

    /// <summary>Raised after the zoom changed, so the window can restyle hit targets and the status.</summary>
    public event Action? ZoomChanged;

    /// <summary>Whether the current zoom is the fit-the-window zoom (nothing to scroll).</summary>
    public bool IsFit { get; private set; } = true;

    /// <summary>Tells the viewport the window's DPI scale (per-monitor v2 windows can move).</summary>
    public void SetDisplayScale(double scale)
    {
        if (scale > 0) DisplayScale = scale;
    }

    /// <summary>
    /// Sizes the stage for a capture and fits it to the window. The capture is laid out at its
    /// own resolution (<paramref name="dpiX"/>), so a capture taken on a 200% display is shown
    /// at the size it had on screen, not twice as large on the 100% display it opens on.
    /// </summary>
    public void SetImage(int width, int height, double dpiX)
    {
        ImageWidth = Math.Max(1, width);
        ImageHeight = Math.Max(1, height);
        double imageScale = dpiX > 0 ? dpiX / 96.0 : 1;
        _stage.Width = ImageWidth / imageScale;
        _stage.Height = ImageHeight / imageScale;
        Fit();
    }

    /// <summary>Zooms so the whole capture is visible (never past its real size).</summary>
    public void Fit()
    {
        double vw = Math.Max(1, _scroll.ViewportWidth - 8), vh = Math.Max(1, _scroll.ViewportHeight - 8);
        double fit = Snipit.Core.ZoomPlan.Fit(_stage.Width, _stage.Height, vw, vh);
        SetZoom(fit, centerOn: null, fit: true);
        // The stage is centred by its container, so fit needs no scrolling at all.
        _scroll.ScrollToHome();
    }

    /// <summary>Shows the capture at its real size, centred on the point that was in the middle.</summary>
    public void ActualSize()
    {
        SetZoom(1, new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2), fit: false);
        _scroll.ScrollToHome();   // 100% is top-left first, the way every image viewer opens one
    }

    /// <summary>One wheel notch (positive = in) around the pointer, keeping that point still.</summary>
    public void Wheel(int delta, Point inViewport)
    {
        double step = Math.Pow(1.2, Math.Max(1, Math.Abs(delta)) / 120.0);
        SetZoom(Snipit.Core.ZoomPlan.Next(_zoom, delta > 0 ? step : 1 / step), inViewport, fit: false);
    }

    /// <summary>Keyboard zoom for accessibility (Ctrl +/-/0).</summary>
    public void ZoomStep(int direction) =>
        SetZoom(Snipit.Core.ZoomPlan.Next(_zoom, direction > 0 ? 1.25 : 1 / 1.25),
            new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2), fit: false);

    /// <summary>Scrolls by a device-independent distance (the number of pixels the pointer moved).</summary>
    public void Pan(double dx, double dy)
    {
        _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - dx);
        _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - dy);
    }

    /// <summary>An image pixel as a point on the stage (before the stage's own zoom is applied).</summary>
    public Point ToStage(double imageX, double imageY) =>
        new(imageX / Math.Max(0.0001, DisplayScale), imageY / Math.Max(0.0001, DisplayScale));

    /// <summary>The size of the stage in device-independent units for a capture of this pixel size.</summary>
    public Size StageSize(int width, int height) =>
        new(width / Math.Max(0.0001, DisplayScale), height / Math.Max(0.0001, DisplayScale));

    private void SetZoom(double zoom, Point? centerOn, bool fit)
    {
        zoom = Math.Clamp(zoom, Snipit.Core.ZoomPlan.MinZoom, Snipit.Core.ZoomPlan.MaxZoom);
        var pointer = centerOn ?? new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2);
        // ScrollViewer offsets are extent units, i.e. already unscaled, so the content point
        // under the pointer is (offset + pointer) / zoom and the new offset follows directly.
        double hx = Snipit.Core.ZoomPlan.KeepPoint(_scroll.HorizontalOffset, pointer.X, _zoom, zoom);
        double vy = Snipit.Core.ZoomPlan.KeepPoint(_scroll.VerticalOffset, pointer.Y, _zoom, zoom);
        bool changed = Math.Abs(_zoom - zoom) > 0.0001;
        _zoom = zoom;
        _scale.ScaleX = _scale.ScaleY = zoom;
        IsFit = fit;
        if (changed) ZoomChanged?.Invoke();
        if (fit || !changed) return;
        _scroll.ScrollToHorizontalOffset(hx);
        _scroll.ScrollToVerticalOffset(vy);
    }
}
