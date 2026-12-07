namespace Snipit.Core;

/// <summary>
/// Zoom arithmetic for the editor canvas (Core, no Windows): which factor fits a capture into
/// a viewport, where the zoom steps land, and which capture point stays under the pointer
/// while the zoom changes. The window owns the scroll viewer; this owns the rules so they can
/// be checked without one.
/// </summary>
public static class ZoomPlan
{
    public const double MinZoom = 0.1, MaxZoom = 8.0;

    /// <summary>
    /// The zoom that shows a whole capture inside a viewport. It never goes above 1×: a small
    /// capture is not blown up just because the window is large (its real size is the truth),
    /// and never below <see cref="MinZoom"/>, where the image would be a thumbnail.
    /// </summary>
    public static double Fit(double contentWidth, double contentHeight, double viewportWidth, double viewportHeight)
    {
        if (contentWidth <= 0 || contentHeight <= 0 || viewportWidth <= 0 || viewportHeight <= 0) return 1;
        double fit = Math.Min(viewportWidth / contentWidth, viewportHeight / contentHeight);
        if (double.IsNaN(fit) || double.IsInfinity(fit)) return 1;
        return Math.Clamp(Math.Min(1, fit), MinZoom, MaxZoom);
    }

    /// <summary>The zoom one step further in or out; clamped, so a key held down cannot leave the range.</summary>
    public static double Next(double zoom, double factor, double min = MinZoom, double max = MaxZoom)
    {
        if (zoom <= 0) return 1;
        if (double.IsNaN(factor) || factor <= 0) return zoom;
        return Math.Clamp(zoom * factor, min, max);
    }

    /// <summary>
    /// The scroll offset that keeps a content point under the pointer when the zoom goes from
    /// <paramref name="oldZoom"/> to <paramref name="newZoom"/>. A scroll offset is measured in
    /// unscaled content units, so the content point at the pointer is
    /// (offset + pointer) / zoom; the new offset is that point at the new zoom, minus the
    /// pointer's place in the viewport. Never negative.
    /// </summary>
    public static double KeepPoint(double offset, double pointer, double oldZoom, double newZoom)
    {
        if (oldZoom <= 0 || newZoom <= 0) return Math.Max(0, offset);
        return Math.Max(0, (offset + pointer) / oldZoom * newZoom - pointer);
    }

    /// <summary>Device-independent units per image pixel: the stage is laid out at image pixels ÷ the display scale, then zoomed.</summary>
    public static double DipPerImage(double zoom, double displayScale) =>
        zoom <= 0 || displayScale <= 0 ? 1 : zoom / displayScale;
}
