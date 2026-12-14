namespace Snipit.Core;

/// <summary>Apply glyph coverage to a straight-alpha BGRA base without touching unmarked bytes.</summary>
public static class WatermarkBlend
{
    public const int MaxSide = 16_384;
    public const int MaxPixels = 16_000_000;

    public static bool Supports(int width, int height) =>
        width is >= 16 and <= MaxSide && height is >= 16 and <= MaxSide && (long)width * height <= MaxPixels;

    /// <summary>Use only the coverage image's alpha channel. Returns null if no pixel changes.</summary>
    public static byte[]? Create(ReadOnlySpan<byte> source, ReadOnlySpan<byte> coverage, byte red, byte green, byte blue,
        int opacityPercent)
    {
        if (source.Length != coverage.Length || source.Length % 4 != 0 || source.Length > MaxPixels * 4)
            throw new ArgumentException("The base and coverage buffers must have the same valid BGRA size.", nameof(coverage));
        if (opacityPercent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(opacityPercent));
        if (opacityPercent == 0) return null;

        byte[]? output = null;
        for (int i = 0; i < source.Length; i += 4)
        {
            int inkAlpha = (coverage[i + 3] * opacityPercent + 50) / 100;
            if (inkAlpha == 0) continue;

            // Source-over with explicit alpha weights. A transparent base pixel has zero
            // weight, so its hidden RGB can never contribute to the newly visible glyph.
            int inkWeight = inkAlpha * 255, oldWeight = source[i + 3] * (255 - inkAlpha);
            int weight = inkWeight + oldWeight;
            byte b = Mix(blue, source[i], inkWeight, oldWeight, weight);
            byte g = Mix(green, source[i + 1], inkWeight, oldWeight, weight);
            byte r = Mix(red, source[i + 2], inkWeight, oldWeight, weight);
            byte a = (byte)((weight + 127) / 255);
            if (r == source[i + 2] && g == source[i + 1] && b == source[i] && a == source[i + 3]) continue;
            output ??= source.ToArray();
            output[i] = b;
            output[i + 1] = g;
            output[i + 2] = r;
            output[i + 3] = a;
        }
        return output;

        static byte Mix(byte ink, byte old, int inkWeight, int oldWeight, int total) =>
            (byte)((ink * inkWeight + old * oldWeight + total / 2) / total);
    }
}
