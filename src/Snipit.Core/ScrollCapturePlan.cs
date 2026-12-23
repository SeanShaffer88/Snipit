namespace Snipit.Core;

/// <summary>Bounds a scrolling session before allocation, and refuses unverifiable seams.
/// UIA plans refer to the full scroll range, never to a clipped height mapped to 100%.</summary>
public static class ScrollCapturePlan
{
    public const int MaxStrips = 40;
    public const int MaxHeight = 32767;
    public const long MaxImageBytes = 128L * 1024 * 1024;
    public const int MinimumOverlap = 8;

    public static bool Fits(int width, int height) => width > 0 && height > 0
        && height <= MaxHeight && (long)width * height * 4 <= MaxImageBytes;

    public static bool TryPlan(int width, int viewport, double viewPercent, out int content, out int[] offsets)
    {
        content = 0;
        offsets = [];
        if (!Fits(width, viewport) || viewport < MinimumOverlap * 2
            || !double.IsFinite(viewPercent) || viewPercent <= 0 || viewPercent > 100) return false;
        double estimated = Math.Round(viewport * 100.0 / viewPercent);
        if (estimated > MaxHeight || !Fits(width, (int)estimated)) return false;
        content = Math.Max(viewport, (int)estimated);
        offsets = ScrollStitch.Plan(viewport, content, Math.Min(48, viewport / 2));
        if (offsets.Length <= MaxStrips) return true;
        offsets = [];
        return false;
    }

    /// <summary>A seam needs observable shared rows, not a lucky single-pixel match. A repeated
    /// frame is zero progress, not an additional strip. A known UIA step must also agree with
    /// the pixel overlap (up to two rows of rounding in the provider's percent).</summary>
    public static bool TryVerifiedAdvance(ReadOnlySpan<byte> accumulated, int height,
        ReadOnlySpan<byte> next, int viewport, int width, int? expectedAdvance, out int overlap)
    {
        overlap = ScrollStitch.FindOverlap(accumulated, height, next, viewport, width);
        int advance = viewport - overlap;
        return overlap >= MinimumOverlap && advance > 0
            && (!expectedAdvance.HasValue || Math.Abs(expectedAdvance.Value - advance) <= 2);
    }
}
