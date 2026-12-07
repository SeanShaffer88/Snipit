using Snipit.Core;

namespace Snipit.SelfTest;

// Performance guards. These are not benchmarks in the measurement sense — they are ceilings
// loose enough for a shared CI machine that only an algorithmic mistake (an accidental
// quadratic, a per-pixel allocation, a regex that backtracks) can break. Every check runs on
// headless Core, so it runs everywhere the rest of the suite does.
static partial class Tests
{
    internal static void Perf()
    {
        Console.WriteLine("Perf: scroll stitching, redaction, text assembly, block copy, undo accounting");

        // A 1200x4000 page walked through a 900 px viewport. Compose copies ~19 MB; the check
        // that matters is that it is a row-block copy, not a per-pixel loop.
        const int width = 1200, viewport = 900, content = 4000, bpp = 4;
        var offsets = ScrollStitch.Plan(viewport, content);
        var strips = new List<ScrollStrip>();
        foreach (int y in offsets)
        {
            var px = new byte[width * viewport * bpp];
            Array.Fill(px, (byte)(y & 0xFF));   // distinct fill per strip: no blend shortcuts
            strips.Add(new ScrollStrip(y, viewport, px));
        }
        var stitch = Bench.Measure($"ScrollStitch.Compose {width}x{content} from {strips.Count} strips", 3, 900,
            () => _ = ScrollStitch.Compose(width, content, strips));
        Report("scroll stitch", stitch);

        // A dense page of recognised words with a card, an address and a token in it: the regexes
        // and the line grouping both run over every word, so this guards the OCR post-processing.
        var words = new List<OcrWord>();
        for (int line = 0; line < 120; line++)
        {
            for (int col = 0; col < 12; col++)
            {
                string text = (line, col) switch
                {
                    (7, 2) => "someone@example.com",
                    (12, 3) => "4111 1111 1111 1111",
                    (18, 4) => "203.0.113.42",
                    (24, 5) => "sk_live_9f8c7b6a5e4d3c2b1a0f",
                    _ => "word" + ((line * 12 + col) % 97),
                };
                words.Add(new OcrWord(text, new RectPx(20 + col * 90, 20 + line * 26, 80, 20)));
            }
        }
        var redact = Bench.Measure($"Redactor.Find {words.Count} words", 3, 600, () => _ = Redactor.Find(words));
        Report("redaction scan", redact);
        var assemble = Bench.Measure($"OcrText.Assemble {words.Count} words", 3, 300, () => _ = OcrText.Assemble(words));
        Report("text assembly", assemble);

        // Block copy out of a full frame: the path every capture and every compose step uses.
        const int srcW = 2560, srcH = 1440;
        var frame = new byte[srcW * srcH * bpp];
        var target = new byte[800 * 600 * bpp];
        var blit = Bench.Measure("PixelBlit.Copy 800x600 out of 2560x1440", 5, 200,
            () => PixelBlit.Copy(frame, srcW * bpp, 200, 150, target, 800 * bpp, 0, 0, 800, 600));
        Report("block copy", blit);

        // Undo accounting runs on every gesture (once per gesture, and per snapshot again for
        // annotation-only edits), so it must stay a small constant per push.
        var budget = new UndoBudget<byte[]>(8 * 1024 * 1024);
        var snapshot = new byte[64 * 1024];
        var push = Bench.Measure("UndoBudget.Push 64 KB x 100", 5, 200,
            () => { for (int i = 0; i < 100; i++) budget.Push(snapshot); });
        Report("undo accounting", push);

        Console.WriteLine("Perf: covered (ceilings are regression guards, not targets)");
    }

    private static void Report(string label, Bench.Result r)
    {
        Check(r.WithinCeiling, $"{label} within ceiling — {r.Line}");
        if (!r.WithinCeiling) Console.WriteLine("    " + r.Line);
    }
}
