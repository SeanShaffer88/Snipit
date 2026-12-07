namespace Snipit.Core;

/// <summary>How tightly the text picker fits the box the user draws around text.</summary>
public enum TextFit
{
    /// <summary>Grow the box outwards to the line boxes of the words it touches (the default).</summary>
    Lines,

    /// <summary>Use the dragged box exactly as drawn, even when it clips the words it holds.</summary>
    Exact,
}

/// <summary>
/// Turns the words an earlier OCR pass found on screen into a tighter reading box
/// (Core, no Windows): a box that is a little too small cuts letters in half and a
/// line-based OCR engine then reads nothing, which is the common reason a small
/// area fails. Growing the drawn box to the full line boxes of the words inside it
/// costs nothing at capture time because the words are already known, and makes a
/// small selection as reliable as a large one.
/// </summary>
public static class TextRegion
{
    /// <summary>A box smaller than this cannot hold readable text; the picker refuses it up front.</summary>
    public static int MinSide => 4;

    /// <summary>Extra pixels added around the fitted box so glyph edges and descenders are kept.</summary>
    public const int Pad = 2;

    /// <summary>
    /// No word lies within the drawn box: whether the box is still worth reading. Very small
    /// empty boxes are the common miss (a click, or a box between two lines), so they are
    /// reported instead of sending a useless capture to the engine.
    /// </summary>
    public static bool WorthReading(RectPx drawn) =>
        !drawn.IsEmpty && drawn.Width >= 16 && drawn.Height >= 6;

    /// <summary>
    /// The reading box for a drawn rectangle: the union of every word that overlaps it,
    /// grown to the words' own line height (and half a line above and below, so ascenders
    /// and descenders are never clipped), plus a small pad, clipped to <paramref name="bounds"/>.
    /// Returns the drawn box unchanged when no word overlaps it or when fitting would not help.
    /// </summary>
    public static RectPx Fit(RectPx drawn, IReadOnlyList<OcrWord> words, RectPx bounds, TextFit fit = TextFit.Lines)
    {
        if (drawn.IsEmpty || fit == TextFit.Exact || words is null || words.Count == 0) return drawn;
        var hit = words.Where(w => !w.Rect.IsEmpty && w.Rect.IntersectsWith(drawn)).ToList();
        if (hit.Count == 0) return drawn;

        var box = drawn;
        foreach (var w in hit) box = box.Union(w.Rect);

        if (fit == TextFit.Lines)
        {
            // One line's worth of body above and below the words that were hit, using the
            // median word height so a stray tall box (an icon OCR mistook for a letter) cannot
            // bloat the capture.
            var heights = hit.Select(w => w.Rect.Height).OrderBy(h => h).ToList();
            int median = Math.Max(1, heights[heights.Count / 2]);
            int slack = Math.Max(2, median / 2);
            box = box.Inflate(slack);
        }

        box = box.Inflate(Pad);
        if (!bounds.IsEmpty) box = box.Intersect(bounds);
        if (box.IsEmpty) return drawn;

        // Never shrink: the user drew the box they wanted, fitting may only add context.
        return box.Width < drawn.Width || box.Height < drawn.Height ? drawn : box;
    }

    /// <summary>
    /// The box an OCR result should be read as. Some engines report coordinates relative to
    /// the supplied bitmap and some relative to the original screen; when the first word's
    /// box fits inside the captured rectangle's size the coordinates are image-local, so the
    /// words are shifted onto the screen. Keeps every caller independent of that detail.
    /// </summary>
    public static IReadOnlyList<OcrWord> ToScreenSpace(IReadOnlyList<OcrWord> words, RectPx capture)
    {
        if (words is null || words.Count == 0 || capture.IsEmpty) return words ?? Array.Empty<OcrWord>();
        bool local = words.Any(w => w.Rect.X >= 0 && w.Rect.Y >= 0 && w.Rect.Right <= capture.Width && w.Rect.Bottom <= capture.Height);
        if (!local) return words;
        return words.Select(w => w with { Rect = w.Rect.Offset(capture.X, capture.Y) }).ToList();
    }
}
