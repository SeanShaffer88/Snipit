using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Snipit.Core;

/// <summary>
/// Hand-written PDF (no package): one page per image, each sized to its image at
/// 96 dpi, carrying the pixels losslessly as a FlateDecode (zlib) RGB image stream.
/// Output is deterministic: no dates, no file IDs. Alpha is not carried — callers
/// pass opaque RGB, one byte each for R, G, B.
/// </summary>
public static class PdfWriter
{
    /// <summary>One page: opaque RGB pixels (one byte each for R, G, B) and its pixel size.</summary>
    public sealed record Page(byte[] Rgb, int Width, int Height);

    /// <summary>Builds a one-page PDF, sized to the image at 96 dpi.</summary>
    public static byte[] Build(ReadOnlySpan<byte> rgb, int width, int height, string? title = null)
    {
        var page = new Page(rgb.ToArray(), width, height);
        Validate(page);
        return BuildPages(new[] { page }, title);
    }

    /// <summary>Builds a PDF with one page per image, each sized to that image at 96 dpi.</summary>
    public static byte[] BuildPages(IReadOnlyList<Page> pages, string? title = null)
    {
        if (pages is null || pages.Count == 0) throw new ArgumentException("At least one page is required.", nameof(pages));
        foreach (var page in pages) Validate(page);

        // Object numbers: 1 catalog, 2 pages node, then per page i (0-based): image 3+2i,
        // page 4+2i, contents 5+2i. The info dictionary is the last object.
        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            null!,
        };
        var kids = new StringBuilder("[");
        for (int i = 0; i < pages.Count; i++)
        {
            if (i > 0) kids.Append(' ');
            kids.Append(4 + 2 * i).Append(" 0 R");
            var page = pages[i];
            string wPt = Points(page.Width), hPt = Points(page.Height);
            byte[] compressed = Compress(page.Rgb);
            objects.Add(StreamObject($"<< /Type /XObject /Subtype /Image /Width {page.Width} /Height {page.Height} " +
                                     $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {compressed.Length} >>", compressed));
            objects.Add(Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {wPt} {hPt}] " +
                              $"/Resources << /XObject << /Im0 {3 + 2 * i} 0 R >> >> /Contents {5 + 2 * i} 0 R >>"));
            objects.Add(StreamObject(null, Ascii($"q {wPt} 0 0 {hPt} 0 0 cm /Im0 Do Q")));
        }
        kids.Append(']');
        objects[1] = Ascii($"<< /Type /Pages /Kids {kids} /Count {pages.Count} >>");
        objects.Add(Ascii($"<< /Title ({Escape(title ?? "Snipit capture")}) /Creator (Snipit) /Producer (Snipit) >>"));

        int count = objects.Count;
        using var outMs = new MemoryStream();
        void Write(ReadOnlySpan<byte> b) => outMs.Write(b);
        Write(Ascii("%PDF-1.4\n"));
        Write(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' }); // binary marker comment, per spec recommendation

        var offsets = new long[count + 1];
        for (int n = 1; n <= count; n++)
        {
            offsets[n] = outMs.Position;
            Write(Ascii($"{n} 0 obj\n"));
            Write(objects[n - 1]);
            Write(Ascii("\nendobj\n"));
        }

        long xrefAt = outMs.Position;
        var xref = new StringBuilder($"xref\n0 {count + 1}\n0000000000 65535 f \n");
        for (int n = 1; n <= count; n++) xref.Append(offsets[n].ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        Write(Ascii(xref.ToString()));
        Write(Ascii($"trailer\n<< /Size {count + 1} /Root 1 0 R /Info {count} 0 R >>\nstartxref\n{xrefAt}\n%%EOF"));
        return outMs.ToArray();
    }

    private static void Validate(Page page)
    {
        if (page.Rgb is null) throw new ArgumentException("A page has no pixels.", nameof(page));
        if (page.Width is < 1 or > 32767) throw new ArgumentException("PDF image width must be 1..32767.", nameof(page));
        if (page.Height is < 1 or > 32767) throw new ArgumentException("PDF image height must be 1..32767.", nameof(page));
        if (page.Rgb.Length != (long)page.Width * page.Height * 3)
            throw new ArgumentException($"Expected {page.Width}x{page.Height}x3 = {(long)page.Width * page.Height * 3} RGB bytes, got {page.Rgb.Length}.", nameof(page));
    }

    private static byte[] Compress(byte[] rgb)
    {
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(rgb);
        return ms.ToArray();
    }

    /// <summary>Pixels to PDF points at 96 dpi (× 72/96), at most two decimals, no trailing zeros.</summary>
    private static string Points(int px) =>
        (px * 0.75).ToString("0.00", CultureInfo.InvariantCulture).TrimEnd('0').TrimEnd('.');

    private static byte[] StreamObject(string? dict, byte[] data)
    {
        using var ms = new MemoryStream();
        if (dict is not null) ms.Write(Ascii(dict + "\n"));
        else ms.Write(Ascii($"<< /Length {data.Length} >>\n"));
        ms.Write(Ascii("stream\n"));
        ms.Write(data);
        ms.Write(Ascii("\nendstream"));
        return ms.ToArray();
    }

    /// <summary>PDF literal-string escaping; non-printable/non-ASCII characters become '?'.</summary>
    private static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c is < ' ' or > '~') sb.Append('?');
            else if (c is '\\' or '(' or ')') sb.Append('\\').Append(c);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);
}
