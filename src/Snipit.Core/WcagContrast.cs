namespace Snipit.Core;

/// <summary>
/// WCAG 2.x contrast ratio between two sRGB colours given as #RRGGBB.
/// Thin adapter over <see cref="ContrastRatio"/>, the one implementation of
/// the WCAG luminance/ratio math in Core — this surface stays because
/// callers and tests use hex strings, and it keeps its strict contract:
/// anything that is not exactly "#RRGGBB" is a <see cref="FormatException"/>.
/// </summary>
public static class WcagContrast
{
    public const double AaNormalText = 4.5;
    public const double AaLargeOrUi = 3.0;

    public static double Ratio(string foregroundHex, string backgroundHex) =>
        ContrastRatio.Between(Parse(foregroundHex), Parse(backgroundHex));

    public static double Luminance(string hex)
    {
        var (r, g, b) = Parse(hex);
        return ContrastRatio.Luminance(r, g, b);
    }

    private static (byte R, byte G, byte B) Parse(string hex)
    {
        if (hex is null || hex.Length != 7 || hex[0] != '#' || !ContrastRatio.TryParse(hex, out var c))
            throw new FormatException("Expected #RRGGBB.");
        return c;
    }
}
