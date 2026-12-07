using Snipit.Core;

namespace Snipit.SelfTest;

// Captured-text logic: selection arithmetic, read policy and the text-mode region fitting.
// The OCR engine itself is Windows', so everything around it is kept headless and tested here.
static partial class Tests
{
    internal static void Text()
    {
        Console.WriteLine("TextSelection");
        {
            var t = "hello world\nsecond line";
            Check(TextSelection.Clamp(new TextRange(6, 5), t.Length) == new TextRange(6, 5), "range inside the text is unchanged");
            Check(TextSelection.Clamp(new TextRange(18, 9), t.Length) == new TextRange(18, t.Length - 18), "range past the end is trimmed");
            Check(TextSelection.Clamp(new TextRange(-4, 3), t.Length).IsEmpty, "range before the text collapses");
            Check(TextRange.Between(9, 3) == new TextRange(3, 6), "a backwards drag maps to the same range");
            Check(TextSelection.WordAt(t, 8) == new TextRange(6, 5), "double-click word");
            Check(TextSelection.WordAt(t, 5) == new TextRange(5, 1), "the space between words selects itself");
            Check(TextSelection.WordAt(t, 0) == new TextRange(0, 5), "first word");
            Check(TextSelection.WordAt(t, t.Length - 1) == new TextRange(19, 4), "last word of the text");
            Check(TextSelection.LineAt(t, 8) == new TextRange(0, 11), "line without its newline");
            Check(TextSelection.LineAt(t, 8, includeBreak: true) == new TextRange(0, 12), "line with its newline");
            Check(TextSelection.LineAt(t, 14) == new TextRange(12, 11), "second line");
            Check(TextSelection.LineAt(t, t.Length) == new TextRange(12, 11), "caret at the very end is still the last line");
            Check(TextSelection.Extract(t, new[] { new TextRange(0, 5) }) == "hello", "extract one range");
            Check(TextSelection.Extract(t, new[] { new TextRange(0, 5), new TextRange(6, 5) }) == "hello\nworld", "separate ranges join with a newline");
            Check(TextSelection.Extract(t, new[] { new TextRange(0, 6), new TextRange(6, 5) }) == "hello world", "touching ranges merge into one run");
            Check(TextSelection.Extract(t, Array.Empty<TextRange>()) == "", "no ranges extracts nothing");
            Check(TextSelection.Extract("", new[] { new TextRange(0, 3) }) == "", "empty text extracts nothing");
            var merged = TextSelection.Merge(new[] { new TextRange(8, 4), new TextRange(0, 4), new TextRange(2, 4), new TextRange(5, 0) });
            Check(merged.Count == 2 && merged[0] == new TextRange(0, 6) && merged[1] == new TextRange(8, 4), "overlapping ranges merge, empty ones drop");
            Check(TextSelection.SelectedLength(new[] { new TextRange(0, 6), new TextRange(3, 6) }) == 9, "selected length counts merged characters once");
            Check(TextSelection.Covers(new[] { new TextRange(3, 4) }, 3) && !TextSelection.Covers(new[] { new TextRange(3, 4) }, 7), "covers half-open range");
            Check(TextSelection.All(t).SequenceEqual(new[] { new TextRange(0, t.Length) }), "select all");
            Check(TextSelection.All("").Count == 0 && TextSelection.All(null!).Count == 0, "select all on empty text selects nothing");
            var spans = TextSelection.LineSpans(new[] { "abc", "de", "f" });
            Check(spans[0] == new TextRange(0, 3) && spans[1] == new TextRange(4, 2) && spans[2] == new TextRange(7, 1), "line spans account for joining newlines");
            Check(TextSelection.Extract("abc\nde\nf", spans) == "abc\nde\nf", "line spans round-trip the text");
            Check(TextSelection.Describe(0, 10).Contains("10 characters", StringComparison.Ordinal), "describe nothing selected");
            Check(TextSelection.Describe(4, 10).Contains("4 of 10", StringComparison.Ordinal), "describe a partial selection");
            Check(TextSelection.Describe(10, 10).Contains("All 10", StringComparison.Ordinal), "describe a full selection");
            Check(TextSelection.Describe(0, 0) == "No text was recognised.", "describe empty text");
        }

        Console.WriteLine("TextRead");
        {
            OcrWord W(string s, int x, int y, int w = 30, int h = 10) => new(s, new RectPx(x, y, w, h));
            var two = new[] { W("second", 0, 30), W("line", 40, 30), W("first", 0, 0), W("row", 40, 1) };
            var read = TextRead.From(two);
            Check(read.Text == "first row\nsecond line", "read: assembled in reading order");
            Check(read.Lines.Count == 2 && read.Lines[0] == "first row", "read: line breakdown");
            Check(read.Error is null && read.Hint is null && read.HasText, "read: success has no error or hint");
            var none = TextRead.From(Array.Empty<OcrWord>());
            Check(!none.HasText && none.Error is null, "read: nothing found is not an error");
            Check(none.Hint is not null && none.Hint.Contains("OCR language", StringComparison.Ordinal), "read: the empty hint says what to try");
            var partial = TextRead.From(new[] { W("   ", 0, 0) });
            Check(!partial.HasText && TextRead.IsEmpty(partial), "read: blank words count as empty");
            var failed = TextReadResult.Failed("no engine");
            Check(failed.Error == "no engine" && TextRead.Explain(failed, true) == "no engine", "read: a failure explains itself");
            Check(TextRead.Explain(none, true).Contains("No text was recognised", StringComparison.Ordinal), "read: empty result is explained");
            Check(TextRead.Explain(read, true).Contains("clipboard", StringComparison.Ordinal), "read: success mentions the clipboard");
            Check(TextRead.Explain(read, true).Contains("2 lines", StringComparison.Ordinal), "read: success counts the lines");
            Check(TextRead.ForClipboard(read.Text, Array.Empty<TextRange>()) == read.Text, "clipboard: nothing selected copies everything");
            Check(TextRead.ForClipboard(read.Text, new[] { new TextRange(0, 5) }) == "first", "clipboard: a selection copies just that part");
            Check(TextRead.ForClipboard(read.Text, new[] { new TextRange(0, 0) }) == read.Text, "clipboard: an empty range falls back to everything");
            Check(TextRead.LineSpans(read)[1] == new TextRange(read.Lines[0].Length + 1, "second line".Length), "read: line spans line up with the text");
            Check(TextRead.TooSmall(new RectPx(0, 0, 3, 10)) && !TextRead.TooSmall(new RectPx(0, 0, 40, 10)), "read: tiny boxes are refused up front");
        }

        Console.WriteLine("TextRegion");
        {
            OcrWord W(string s, int x, int y, int w = 30, int h = 10) => new(s, new RectPx(x, y, w, h));
            var bounds = new RectPx(0, 0, 1920, 1080);
            var words = new[] { W("alpha", 100, 100), W("beta", 140, 100), W("gamma", 100, 130) };
            Check(TextRegion.Fit(new RectPx(100, 100, 70, 10), words, bounds) is var exact && exact.Contains(100, 100), "fit: the drawn box is kept as a floor");
            var tight = TextRegion.Fit(new RectPx(120, 104, 20, 4), words, bounds);
            Check(tight.Width > 20 && tight.X <= 120 && tight.Y < 104, "fit: a too-small box grows around the words it touches");
            Check(tight.X <= 100 && tight.Right >= 130 && tight.Y <= 100 && tight.Bottom >= 110, "fit: the grown box fully covers the word it touched");
            var wide = TextRegion.Fit(new RectPx(110, 102, 60, 8), words, bounds);
            Check(wide.Right >= 170, "fit: both words are covered when the box touches both");
            var lower = TextRegion.Fit(new RectPx(120, 132, 20, 6), words, bounds);
            Check(lower.Bottom >= 140 && lower.Y <= 130, "fit: the second line is covered when that is what was drawn");
            Check(TextRegion.Fit(new RectPx(600, 600, 100, 40), words, bounds) == new RectPx(600, 600, 100, 40), "fit: no words touched -> the drawn box");
            Check(TextRegion.Fit(new RectPx(120, 104, 20, 4), words, bounds, TextFit.Exact) == new RectPx(120, 104, 20, 4), "fit: Exact never changes the box");
            Check(TextRegion.Fit(new RectPx(120, 104, 20, 4), Array.Empty<OcrWord>(), bounds) == new RectPx(120, 104, 20, 4), "fit: no OCR data -> the drawn box");
            var clipped = TextRegion.Fit(new RectPx(1900, 1070, 15, 8), new[] { W("x", 1900, 1070, 30, 12) }, bounds);
            Check(clipped.Right <= bounds.Right && clipped.Bottom <= bounds.Bottom, "fit: the result is clipped to the desktop");
            Check(TextRegion.WorthReading(new RectPx(0, 0, 40, 10)) && !TextRegion.WorthReading(new RectPx(0, 0, 8, 10)) &&
                  !TextRegion.WorthReading(new RectPx(0, 0, 40, 3)), "worth reading: tiny or sliver boxes are not");
        }

        Console.WriteLine("OcrScale");
        {
            Check(OcrScale.Factor(60, 20) == 4, "scale: tiny text is enlarged 4x");
            Check(OcrScale.Factor(450, 100) == 2, "scale: medium text 2x");
            Check(OcrScale.Factor(900, 200) == 1 && OcrScale.Factor(1920, 1080) == 1, "scale: a comfortable capture is not touched");
            Check(OcrScale.Factor(0, 10) == 1, "scale: no size -> 1x");
            Check(OcrScale.Plan(30, 10) == (120, 40, 4), "scale: plan multiplies both sides");
            var words = new[] { new OcrWord("ab", new RectPx(8, 4, 20, 12)) };
            var back = OcrScale.Unscale(words, 3);
            Check(back[0].Rect == new RectPx(2, 1, 8, 5), "scale: boxes map back onto the original pixels");
            Check(OcrScale.Unscale(words, 1).SequenceEqual(words), "scale: 1x leaves the words alone");
            Check(OcrScale.Unscale(Array.Empty<OcrWord>(), 4).Count == 0, "scale: no words -> nothing");
            var shifted = OcrScale.Unscale(words, 1, 500, 300);
            Check(shifted[0].Rect == new RectPx(508, 304, 20, 12), "scale: origin offset applies at 1x");
        }
    }
}
