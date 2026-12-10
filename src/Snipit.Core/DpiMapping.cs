namespace Snipit.Core;

/// <summary>
/// The map between device-independent units (DIP, the unit a WPF overlay
/// draws in) and physical pixels (the unit a capture uses), for one
/// monitor. Each monitor has its own scale. A point is mapped with the
/// scale of the monitor that holds it. Rect edges are mapped, not the
/// size, so a rect keeps its exact physical span at any scale.
/// All math here is pure. The tests drive it with simulated monitor mixes.
/// Real multi-monitor runtime stays Unverified until a field run proves it.
/// </summary>
public static class DpiMapping
{
    /// <summary>One DIP value in physical pixels, at a monitor DPI.</summary>
    public static int DipToPhysical(double dip, uint dpi) =>
        (int)Math.Round(dip * dpi / 96.0, MidpointRounding.AwayFromZero);

    /// <summary>One physical pixel value in DIP, at a monitor DPI.</summary>
    public static double PhysicalToDip(int physical, uint dpi) =>
        dpi == 0 ? physical : physical * 96.0 / dpi;

    /// <summary>
    /// A rect drawn in DIP on one monitor, as a physical rect in virtual
    /// desktop space. The monitor bounds are physical. The DIP origin of a
    /// monitor is its physical origin divided by its scale.
    /// </summary>
    public static RectPx DipRectToPhysical(double x, double y, double width, double height, MonitorInfo monitor)
    {
        double scale = monitor.Scale <= 0 ? 1.0 : monitor.Scale;
        int left = monitor.Bounds.X + (int)Math.Round(x * scale, MidpointRounding.AwayFromZero);
        int top = monitor.Bounds.Y + (int)Math.Round(y * scale, MidpointRounding.AwayFromZero);
        int right = monitor.Bounds.X + (int)Math.Round((x + width) * scale, MidpointRounding.AwayFromZero);
        int bottom = monitor.Bounds.Y + (int)Math.Round((y + height) * scale, MidpointRounding.AwayFromZero);
        return RectPx.FromLtrb(left, top, right, bottom);
    }

    /// <summary>A physical rect on one monitor, as DIP values local to that monitor.</summary>
    public static (double X, double Y, double Width, double Height) PhysicalRectToDip(RectPx physical, MonitorInfo monitor)
    {
        double scale = monitor.Scale <= 0 ? 1.0 : monitor.Scale;
        return ((physical.X - monitor.Bounds.X) / scale,
                (physical.Y - monitor.Bounds.Y) / scale,
                physical.Width / scale,
                physical.Height / scale);
    }

    /// <summary>
    /// A physical point, as DIP local to the monitor that holds it.
    /// The monitor is found in physical space first, so a point near a
    /// seam lands on the right monitor and uses the right scale.
    /// </summary>
    public static (MonitorInfo? Monitor, double X, double Y) PhysicalPointToDip(
        IReadOnlyList<MonitorInfo> monitors, int physicalX, int physicalY)
    {
        var monitor = VirtualDesktop.MonitorAt(monitors, physicalX, physicalY);
        if (monitor is null) return (null, physicalX, physicalY);
        double scale = monitor.Scale <= 0 ? 1.0 : monitor.Scale;
        return (monitor, (physicalX - monitor.Bounds.X) / scale, (physicalY - monitor.Bounds.Y) / scale);
    }
}
