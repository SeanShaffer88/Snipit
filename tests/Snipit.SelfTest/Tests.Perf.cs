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
        Tests.Area("Perf: scroll stitching, redaction, text assembly, block copy, undo accounting");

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

        // FindOverlap, no-match (RESOURCE-REVIEW §3.1): the end-of-page case, previously a
        // full compare of every candidate (~0.5–3.3 s at this size). With the row probe it
        // must stay far under the ceiling; a regression to naive compares breaks it loudly.
        const int ovW = 2560, ovH = 1400;
        var ovAcc = new byte[ovW * ovH * bpp];
        var ovStrip = new byte[ovW * ovH * bpp];
        for (int y = 0; y < ovH; y++)
        {
            Array.Fill(ovAcc, (byte)(y & 0xFF), y * ovW * bpp, ovW * bpp);
            Array.Fill(ovStrip, (byte)((y + 1) & 0xFF), y * ovW * bpp, ovW * bpp);
        }
        var overlap = Bench.Measure($"ScrollStitch.FindOverlap no-match {ovW}x{ovH}", 5, 50,
            () => _ = ScrollStitch.FindOverlap(ovAcc, ovH, ovStrip, ovH, ovW));
        Report("overlap search", overlap);

        // ScrollBuffer growth (§3.2): 20 strips appended to a growing buffer. The old
        // allocate-and-copy-per-strip shape is quadratic in the accumulated height; the
        // ceiling guards the amortised shape, not the exact constant.
        const int bufW = 1200, bufView = 900, bufTake = 450;
        var bufStrip = new byte[bufW * bufView * bpp];
        Array.Fill(bufStrip, (byte)0x5A);
        var growth = Bench.Measure($"ScrollBuffer append 20 strips {bufW}x{bufView}", 3, 300,
            () =>
            {
                var buf = new ScrollBuffer(bufW, bufStrip, bufView);
                for (int i = 0; i < 20; i++) buf.Append(bufStrip, bufView - bufTake, bufTake);
                _ = buf.Height;
            });
        Report("scroll buffer growth", growth);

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

        // Alternating narrow and wide runs force millions of queued segments in a 4K
        // region. This is a deliberately awkward input for the scanline work stack.
        const int fillW = 3840, fillH = 2160;
        var stripes = new byte[fillW * fillH * bpp];
        for (int y = 1; y < fillH; y += 2)
            for (int x = 1; x < fillW; x += 2)
                stripes[(y * fillW + x) * bpp] = 1;
        var fill = Bench.Measure("ContiguousFill.Create 3840x2160 alternating runs", 3, 750,
            () => _ = ContiguousFill.Create(stripes, fillW, fillH, 0, 0, 255, 0, 0));
        Report("contiguous fill", fill);

        Tests.Area("Perf: covered (ceilings are regression guards, not targets)");
    }

    private static void Report(string label, Bench.Result r)
    {
        Check(r.WithinCeiling, $"{label} within ceiling — {r.Line}");
        if (!r.WithinCeiling) Console.WriteLine("    " + r.Line);
    }
}
