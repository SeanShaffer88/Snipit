using Snipit.Core;

namespace Snipit.SelfTest;

// Editor building blocks: delay cycle, PDF batching, privacy effects, pixel scaling
// and the annotation data model. Pure Core logic, no UI.
static partial class Tests
{
    internal static void Editor()
    {
        Console.WriteLine("Delay cycle");
        Check(DelayCycle.Steps.SequenceEqual([0, 3, 5, 10, 30]), "delay steps include 30 s");
        int flow = 0;
        for (int i = 0; i < DelayCycle.Steps.Count; i++) flow = DelayCycle.Next(flow);
        Check(flow == 0 && DelayCycle.Next(30) == 0, "cycle wraps back to 0 after 30");
        Check(DelayCycle.Sanitize(30) == 30 && DelayCycle.Sanitize(7) == 0, "sanitize keeps known steps");

        Console.WriteLine("PDF writer (multi-page)");
        var rgb1 = new byte[4 * 4 * 3];
        Array.Fill(rgb1, (byte)200);
        var rgb2 = new byte[2 * 2 * 3];
        Array.Fill(rgb2, (byte)30);
        var pdf = PdfWriter.BuildPages(
            new List<PdfWriter.Page> { new(rgb1, 4, 4), new(rgb2, 2, 2) }, "Snipit images");
        string text = System.Text.Encoding.ASCII.GetString(pdf);
        Check(text.StartsWith("%PDF-1.4"), "PDF header");
        Check(CountOccurrences(text, "/Subtype /Image") == 2, "one image object per page");
        Check(text.Contains("/Count 2"), "pages node counts both pages");
        Check(CountOccurrences(text, "/Type /Page\n") + CountOccurrences(text, "/Type /Page ") == 2, "exactly two page objects");
        Check(text.EndsWith("%%EOF\n") || text.EndsWith("%%EOF"), "PDF ends with EOF marker");
        var single = PdfWriter.Build(rgb1, 4, 4, "one");
        Check(System.Text.Encoding.ASCII.GetString(single).Contains("/Count 1"), "single-page build still works");

        Console.WriteLine("Pixelate effect");
        var px = new byte[4 * 4 * 4];
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                int i = (y * 4 + x) * 4;
                px[i] = (byte)(x * 4); px[i + 1] = 0; px[i + 2] = 0; px[i + 3] = 255;
            }
        EditEffects.Pixelate(px, 4, 4, new RectPx(0, 0, 4, 4), 2);
        Check(At(px, 4, 0, 0) == 2 && At(px, 4, 1, 1) == 2, "left block averaged to its mean");
        Check(At(px, 4, 2, 0) == 10 && At(px, 4, 3, 3) == 10, "right block averaged to its mean");
        Check(At(px, 4, 0, 0) == 2, "alpha preserved by pixelate");

        Console.WriteLine("Blur effect");
        var flat = new byte[8 * 8 * 4];
        for (int i = 0; i < flat.Length; i += 4) { flat[i] = 10; flat[i + 1] = 20; flat[i + 2] = 30; flat[i + 3] = 255; }
        EditEffects.Blur(flat, 8, 8, new RectPx(0, 0, 8, 8), 3);
        Check(At(flat, 8, 4, 4) == 10 && At(flat, 8, 0, 7) == 10, "uniform region survives blur");

        var edge = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                edge[(y * 8 + x) * 4] = (byte)(x < 4 ? 0 : 255);
        EditEffects.Blur(edge, 8, 8, new RectPx(0, 0, 8, 8), 2);
        int mid = At(edge, 8, 3, 4);
        Check(mid is > 0 and < 255, "sharp edge is smoothed");

        var kept = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                kept[(y * 8 + x) * 4] = (byte)(x < 4 ? 0 : 255);
        EditEffects.Blur(kept, 8, 8, new RectPx(0, 0, 4, 8), 2);
        Check(At(kept, 8, 2, 4) == 0, "inside the restricted region blur still runs");
        Check(At(kept, 8, 6, 4) == 255 && At(kept, 8, 6, 0) == 255, "pixels outside the region are untouched");

        Console.WriteLine("Pixel blit (mirror and round)");
        var src = new byte[2 * 4];
        src[0] = 1; src[1] = 2; src[2] = 3; src[3] = 4;
        src[4] = 5; src[5] = 6; src[6] = 7; src[7] = 8;
        var dst = new byte[2 * 4];
        PixelBlit.ScaleCopy(src, 2 * 4, 2, 1, dst, 2 * 4, 0, 0, 2, 1, mirrored: true);
        Check(dst[0] == 5 && dst[1] == 6 && dst[7] == 4, "mirror flips source horizontally");

        var src5 = new byte[5 * 5 * 4];
        for (int i = 0; i < src5.Length; i++) src5[i] = (byte)(i % 251 + 1);
        var dst5 = new byte[5 * 5 * 4];
        Array.Fill(dst5, (byte)0xAA);
        PixelBlit.ScaleCopy(src5, 5 * 4, 5, 5, dst5, 5 * 4, 0, 0, 5, 5, round: true);
        Check(dst5[0] == 0xAA && dst5[3] == 0xAA, "round clips the corners");
        int center = (2 * 5 + 2) * 4;
        Check(dst5[center] == src5[center] && dst5[center + 3] == src5[center + 3], "round keeps the center pixel");

        Console.WriteLine("Annotation model");
        var shape = new EditShape(EditShapeKind.Arrow, 10, 20, 4, 8, "#E5484D", 2);
        Check(shape.Bounds() == new RectPx(4, 8, 6, 12), "bounds normalise reversed drag");
        var dot = new EditShape(EditShapeKind.Step, 5, 5, 5, 5, "#2D9CFF", 2, Number: 3);
        Check(dot.Bounds() == new RectPx(5, 5, 0, 0), "zero-size bounds stay valid");

        Console.WriteLine("TGA writer");
        var tgaPixels = new byte[2 * 2 * 4];
        for (int i = 0; i < tgaPixels.Length; i++) tgaPixels[i] = (byte)(i + 1);
        using var tgaMs = new MemoryStream();
        TgaWriter.Write(tgaMs, tgaPixels, 2, 2);
        byte[] tga = tgaMs.ToArray();
        Check(tga.Length == 18 + 16, "TGA size is header plus raw pixels");
        Check(tga[0] == 0 && tga[1] == 0 && tga[2] == 2, "TGA header is type 2 uncompressed");
        Check(tga[12] == 2 && tga[13] == 0 && tga[14] == 2 && tga[15] == 0, "TGA dimensions are little-endian");
        Check(tga[16] == 32 && tga[17] == 0x28, "TGA is 32-bit, top-down with alpha");
        Check(tga[18] == 1 && tga[18 + 15] == 16, "pixel bytes are written in BGRA order");
    }

    private static int At(byte[] bgra, int w, int x, int y) => bgra[(y * w + x) * 4];

    private static int CountOccurrences(string haystack, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = haystack.IndexOf(needle, idx, System.StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }
}
