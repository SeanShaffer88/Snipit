namespace Snipit.Core;

/// <summary>Shared ring dimensions for the runtime and schematic preview. The label
/// boxes are fitted for two-line captions on the seven-sector ring, not scaled arbitrarily.</summary>
public readonly record struct RadialMetrics(double Diameter, double Inner, double Outer, double LabelRadius, double OuterLabelWidth)
{
    public double Center => Diameter / 2;
    public double SurfaceHeight => Diameter + 48;
    public double SettingsTop => Diameter + 8;
    public static RadialMetrics For(int outerCount) => RadialLayout.OuterCount(outerCount) switch
    {
        7 => new(378, 55, 186, 126, 80),
        6 => new(354, 55, 174, 118, 86),
        _ => new(326, 52, 160, 106, 90),
    };

    // Keep at least ~12 DIP text at normal scale; if a compact work area cannot
    // accommodate the ring, use a native accessible list, not microscopic wedges.
    public bool FitsRing(RectPx work, double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        return work.Width / scale >= Diameter * 0.92 && work.Height / scale >= SurfaceHeight * 0.92;
    }
}
