namespace Snipit.Core;

/// <summary>The outcome of reading one box on screen.</summary>
/// <param name="Text">Recognised text, in reading order; empty when nothing was found.</param>
/// <param name="Lines">The same text line by line, for line highlighting.</param>
/// <param name="Error">Why the read could not happen at all (no OCR language, engine failure); null on success.</param>
/// <param name="Hint">Help for the common empty case ("select a little more", "nothing to read here"); null when text was found.</param>
public sealed record TextReadResult(string Text, IReadOnlyList<string> Lines, string? Error, string? Hint)
{
    /// <summary>
    /// The engine line for this read (from OcrNotice): the name of the
    /// engine that read the capture, or the fallback text when LensText
    /// failed and Windows OCR read the capture. Null = no engine ran.
    /// </summary>
    public string? Notice { get; init; }

    public static TextReadResult Failed(string error) => new("", Array.Empty<string>(), error, null);

    public bool HasText => Text.Length > 0;
}

/// <summary>
/// The policy of Text mode, kept out of the window so it is testable: which box gets read,
/// how an empty result is explained, and how a selection is turned into clipboard text.
/// The OS does the recognition; this owns everything around it.
/// </summary>
public static class TextRead
{
    /// <summary>Assembles OCR words into the text surface: plain text plus its line breakdown.</summary>
    public static TextReadResult From(IReadOnlyList<OcrWord> words)
    {
        var lines = OcrText.GroupLines(words)
            .Select(line => string.Join(" ", line.OrderBy(w => w.Rect.X).Select(w => w.Text.Trim())))
            .Where(line => line.Length > 0)
            .ToList();
        return new TextReadResult(string.Join("\n", lines), lines, null, lines.Count > 0 ? null : EmptyHint(words));
    }

    /// <summary>The explanation shown when a read found nothing.</summary>
    public static string EmptyHint(IReadOnlyList<OcrWord>? words) => words is { Count: > 0 }
        ? "The engine saw something in the box but not readable text. Try a slightly bigger box around whole lines."
        : "No text was recognised in the box. Draw the box wider so it holds whole words and lines, or check that an OCR language is installed under Windows Settings → Language.";

    /// <summary>A one-line note when the box is too small to hold text at all.</summary>
    public static bool TooSmall(RectPx drawn) =>
        !drawn.IsEmpty && (drawn.Width < TextRegion.MinSide || drawn.Height < TextRegion.MinSide);

    /// <summary>
    /// Text mode always reads a strict subset of what the user can see: an empty result is a
    /// normal outcome, so the caller reports it in the panel instead of failing the session.
    /// </summary>
    public static bool IsEmpty(TextReadResult result) => !result.HasText && result.Error is null;

    /// <summary>The clipboard text for a selection: the selected part, or everything when nothing is selected.</summary>
    public static string ForClipboard(string text, IEnumerable<TextRange> selection)
    {
        var ranges = selection?.ToList() ?? new List<TextRange>();
        string selected = TextSelection.Extract(text, ranges);
        return selected.Length > 0 ? selected : text;
    }

    /// <summary>
    /// The line spans of a read result: used to highlight recognised lines and to drive
    /// control-click line selection without depending on a word list.
    /// </summary>
    public static IReadOnlyList<TextRange> LineSpans(TextReadResult result) => TextSelection.LineSpans(result.Lines);

    /// <summary>
    /// A calm status for the panel: what happened, and the next thing to try.
    /// The engine line comes first when a read ran, so the panel always
    /// names the engine that read the capture.
    /// </summary>
    public static string Explain(TextReadResult result, bool autoCopied)
    {
        if (result.Error is not null) return result.Error;
        string engine = result.Notice is null ? "" : result.Notice + " ";
        if (!result.HasText) return engine + (result.Hint ?? EmptyHint(null));
        string lead = autoCopied
            ? "The whole text is on the clipboard."
            : "Select the text you want, then Copy selection (Ctrl+C works too).";
        return engine + lead + " " + (result.Lines.Count == 1 ? "1 line recognised." : $"{result.Lines.Count} lines recognised.");
    }
}
