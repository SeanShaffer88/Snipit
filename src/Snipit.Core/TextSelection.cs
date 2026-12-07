namespace Snipit.Core;

/// <summary>A half-open range of characters in a text: <c>[Start, Start + Length)</c>.</summary>
public readonly record struct TextRange(int Start, int Length)
{
    public static readonly TextRange Empty = new(0, 0);

    public int End => Start + Length;
    public bool IsEmpty => Length <= 0;

    /// <summary>A range from two character positions in either order.</summary>
    public static TextRange Between(int a, int b) =>
        a <= b ? new TextRange(a, b - a) : new TextRange(b, a - b);

    public bool Contains(int index) => !IsEmpty && index >= Start && index < End;

    /// <summary>True when the two ranges share at least one character (touching ranges do not overlap).</summary>
    public bool Overlaps(TextRange other) => !IsEmpty && !other.IsEmpty && Start < other.End && other.Start < End;
}

/// <summary>
/// Text-selection arithmetic for the captured-text panel: caret/word/line lookup and
/// multi-range selection (Ctrl+click lines, shift+drag). Pure string math, no WPF, so
/// the behaviour of "copy selection" is testable without a window.
/// </summary>
public static class TextSelection
{
    /// <summary>Characters that count as part of a word for double-click selection.</summary>
    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '\'' or '-';

    /// <summary>Trims a range to the text, dropping anything past its end.</summary>
    public static TextRange Clamp(TextRange range, int textLength)
    {
        int length = Math.Max(0, textLength);
        int start = Math.Clamp(range.Start, 0, length);
        int end = Math.Clamp(range.End, start, length);
        return new TextRange(start, end - start);
    }

    public static int SelectedLength(IEnumerable<TextRange> ranges)
    {
        int total = 0;
        foreach (var r in Merge(ranges)) total += r.Length;
        return total;
    }

    /// <summary>True when the character at <paramref name="index"/> is inside any selected range.</summary>
    public static bool Covers(IEnumerable<TextRange> ranges, int index)
    {
        foreach (var r in ranges) if (r.Contains(index)) return true;
        return false;
    }

    /// <summary>
    /// Sorts ranges, drops empty ones and merges overlapping or touching ranges, so a
    /// selection can be held as a minimal, ordered set (no character selected twice).
    /// </summary>
    public static IReadOnlyList<TextRange> Merge(IEnumerable<TextRange> ranges)
    {
        var sorted = ranges.Where(r => !r.IsEmpty).OrderBy(r => r.Start).ThenBy(r => r.End).ToList();
        var merged = new List<TextRange>(sorted.Count);
        foreach (var r in sorted)
        {
            if (merged.Count > 0 && r.Start <= merged[^1].End)
            {
                var last = merged[^1];
                int end = Math.Max(last.End, r.End);
                merged[^1] = new TextRange(last.Start, end - last.Start);
            }
            else merged.Add(r);
        }
        return merged;
    }

    /// <summary>
    /// The selected text, in document order. Separate ranges (control-clicked lines, for
    /// example) are joined with a newline so copying them reads as lines.
    /// </summary>
    public static string Extract(string text, IEnumerable<TextRange> ranges)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var parts = new List<string>();
        foreach (var r in Merge(ranges))
        {
            var c = Clamp(r, text.Length);
            if (!c.IsEmpty) parts.Add(text.Substring(c.Start, c.Length));
        }
        return string.Join("\n", parts);
    }

    /// <summary>The whole text as one selection (Ctrl+A).</summary>
    public static IReadOnlyList<TextRange> All(string text) =>
        string.IsNullOrEmpty(text) ? Array.Empty<TextRange>() : new[] { new TextRange(0, text.Length) };

    /// <summary>
    /// The line containing <paramref name="index"/>, without its terminating newline unless
    /// <paramref name="includeBreak"/> is set (triple-click select-line behaviour).
    /// </summary>
    public static TextRange LineAt(string text, int index, bool includeBreak = false)
    {
        if (string.IsNullOrEmpty(text)) return TextRange.Empty;
        index = Math.Clamp(index, 0, text.Length);
        int start = index;
        while (start > 0 && text[start - 1] != '\n') start--;
        int end = index;
        while (end < text.Length && text[end] != '\n') end++;
        if (includeBreak && end < text.Length) end++;
        return new TextRange(start, end - start);
    }

    /// <summary>The word containing <paramref name="index"/>; a non-word character selects itself.</summary>
    public static TextRange WordAt(string text, int index)
    {
        if (string.IsNullOrEmpty(text)) return TextRange.Empty;
        index = Math.Clamp(index, 0, text.Length - 1);
        if (!IsWordChar(text[index])) return new TextRange(index, 1);
        int start = index;
        while (start > 0 && IsWordChar(text[start - 1])) start--;
        int end = index + 1;
        while (end < text.Length && IsWordChar(text[end])) end++;
        return new TextRange(start, end - start);
    }

    /// <summary>
    /// The line ranges of <paramref name="lineTexts"/> inside the text produced by joining
    /// them with newlines — the mapping the panel uses to highlight recognised lines.
    /// </summary>
    public static IReadOnlyList<TextRange> LineSpans(IReadOnlyList<string> lineTexts)
    {
        var spans = new List<TextRange>(lineTexts.Count);
        int at = 0;
        foreach (string line in lineTexts)
        {
            spans.Add(new TextRange(at, line.Length));
            at += line.Length + 1;   // the joining newline
        }
        return spans;
    }

    /// <summary>A short, human status line for a selection: "Selected 12 of 340 characters."</summary>
    public static string Describe(int selectedLength, int textLength)
    {
        if (textLength <= 0) return "No text was recognised.";
        if (selectedLength <= 0) return $"{textLength} characters — drag over the text to select part of it.";
        if (selectedLength >= textLength) return $"All {textLength} characters selected.";
        return $"Selected {selectedLength} of {textLength} characters.";
    }
}
