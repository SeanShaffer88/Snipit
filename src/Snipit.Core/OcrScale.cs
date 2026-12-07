namespace Snipit.Core;

/// <summary>
/// Recognition quality for small captures. The Windows OCR engine honours the bitmap's
/// resolution field: a 40×10 px crop handed over at 96 DPI is tiny text and reads poorly,
/// while the same pixels at 288 DPI are the same picture at three times the density and
/// read well. This is the integer upscale that decision needs — pure arithmetic, so the
/// rule ("never shrink, at most 4×, leave a large capture alone") is testable without the
/// engine.
/// </summary>
public static class OcrScale
{
    /// <summary>Captures at or above this size already read well; enlarging them only costs time.</summary>
    public const int ComfortableLongSide = 900;

    public const int MinFactor = 1, MaxFactor = 4;

    /// <summary>
    /// The integer factor to read a capture at. Small text is enlarged up to
    /// <see cref="MaxFactor"/>×; a capture whose long side is already
    /// <see cref="ComfortableLongSide"/> stays at 1×. Never returns less than 1.
    /// </summary>
    public static int Factor(int width, int height)
    {
        if (width <= 0 || height <= 0) return MinFactor;
        double longSide = Math.Max(width, height);
        double factor = Math.Ceiling(ComfortableLongSide / longSide);
        return (int)Math.Clamp(factor, MinFactor, MaxFactor);
    }

    /// <summary>The size a capture of (width, height) is read at, and the factor used.</summary>
    public static (int Width, int Height, int Factor) Plan(int width, int height)
    {
        int factor = Factor(width, height);
        return (Math.Max(1, width * factor), Math.Max(1, height * factor), factor);
    }

    /// <summary>
    /// Maps word boxes recognised in an enlarged image back onto the original pixels. Every
    /// edge is floored/ceiled so a map scale cannot shrink a word below the pixels it covers.
    /// </summary>
    public static IReadOnlyList<OcrWord> Unscale(IReadOnlyList<OcrWord> words, int factor, int originX = 0, int originY = 0)
    {
        if (words is null || words.Count == 0) return Array.Empty<OcrWord>();
        if (factor <= 1) return originX == 0 && originY == 0
            ? words
            : words.Select(w => w with { Rect = w.Rect.Offset(originX, originY) }).ToList();
        return words.Select(w =>
        {
            var r = w.Rect;
            int x = (int)Math.Floor((double)r.X / factor) + originX;
            int y = (int)Math.Floor((double)r.Y / factor) + originY;
            int right = (int)Math.Ceiling((double)r.Right / factor) + originX;
            int bottom = (int)Math.Ceiling((double)r.Bottom / factor) + originY;
            return w with { Rect = new RectPx(x, y, Math.Max(1, right - x), Math.Max(1, bottom - y)) };
        }).ToList();
    }
}
