using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

internal static class Exporter
{
    public static string OutputFolder(Preferences prefs) =>
        OutputNaming.ResolveFolder(prefs.OutputFolder, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));

    public static string DatedOutputFolder(Preferences prefs, DateTime time) =>
        NamePattern.ResolveFolder(OutputFolder(prefs), prefs.CaptureFolderPattern, time);

    public static string AutomaticPath(Preferences prefs, string defaultName, DateTime time) =>
        OutputNaming.Automatic(OutputFolder(prefs), prefs.CaptureFolderPattern, prefs.CaptureNamePattern,
            defaultName, time, path => File.Exists(path) || Directory.Exists(path));

    /// <summary>Write the image atomically (temp file, flush, move). Returns the final path.</summary>
    public static string Save(BitmapSource image, Preferences prefs, string? pathOverride = null) =>
        SaveImage(image, prefs, pathOverride, prefs.ImageFormat);

    public static string SaveSmallerPng(BitmapSource image, Preferences prefs) =>
        SaveImage(image, prefs, null, "png", $"-{image.PixelWidth}x{image.PixelHeight}");

    private static string SaveImage(BitmapSource image, Preferences prefs, string? pathOverride, string defaultFormat,
        string suffix = "")
    {
        // Generated names never overwrite an earlier capture (two saves can land in the
        // same millisecond); a path the user named explicitly may overwrite, as asked.
        DateTime time = DateTime.Now;
        string fileName = OutputNaming.FileName(time, defaultFormat);
        string defaultName = Path.GetFileNameWithoutExtension(fileName) + suffix + Path.GetExtension(fileName);
        string Automatic() => AutomaticPath(prefs, defaultName, time);
        string path = pathOverride ?? Automatic();
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        string Finish(Action<FileStream> write)
        {
            string saved = WriteAtomic(path, write, pathOverride is null ? Automatic : null);
            Log.Info($"Saved {saved}");
            if (pathOverride is null) CaptureLibrary.TrackSaved(saved, Path.GetExtension(saved).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
                ? LibraryKind.Pdf : LibraryKind.Image);
            return saved;
        }

        // The bytes written always match the file name: the format comes from the
        // path's extension (falling back to the configured format), never silently PNG.
        string format = ImageFormats.FromPath(path, defaultFormat);

        if (format == "apng")
        {
            // A still saved as APNG is a proper one-frame APNG: WPF's PNG bytes
            // carried into the hand-rolled animation container.
            var pngEnc = new PngBitmapEncoder();
            pngEnc.Frames.Add(BitmapFrame.Create(image));
            using var ms = new MemoryStream();
            pngEnc.Save(ms);
            byte[] png = ms.ToArray();
            return Finish(fs => { using var w = new ApngWriter(fs, png, 0); });
        }

        if (format == "pdf")
        {
            // Pixels embedded losslessly as RGB (no alpha).
            return Finish(fs => fs.Write(PdfWriter.BuildPages(new[] { ToPdfPage(image) }, "Snipit capture")));
        }

        if (format == "tga")
        {
            // Uncompressed 32-bit BGRA via the hand-rolled writer; alpha is carried.
            var bgra32 = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int w = bgra32.PixelWidth, h = bgra32.PixelHeight, stride = w * 4;
            var pixels = new byte[stride * h];
            bgra32.CopyPixels(pixels, stride, 0);
            return Finish(fs => TgaWriter.Write(fs, pixels, w, h));
        }

        BitmapSource src = ImageFormats.FlattensAlpha(format)
            ? new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0) // JPEG/BMP/GIF have no usable alpha
            : image;
        BitmapEncoder enc = format switch
        {
            "jpg" => new JpegBitmapEncoder { QualityLevel = 92 },
            "bmp" => new BmpBitmapEncoder(),
            "gif" => new GifBitmapEncoder(),
            "tif" => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
            _ => new PngBitmapEncoder(),
        };
        enc.Frames.Add(BitmapFrame.Create(src));

        return Finish(fs => enc.Save(fs));
    }

    /// <summary>Converts an image into a PDF page (opaque RGB, the form the PDF writer embeds).</summary>
    public static PdfWriter.Page ToPdfPage(BitmapSource image)
    {
        var bgr = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        int w = bgr.PixelWidth, h = bgr.PixelHeight, stride = w * 3;
        var bgrBytes = new byte[stride * h];
        bgr.CopyPixels(bgrBytes, stride, 0);
        var rgb = new byte[stride * h];
        for (int i = 0; i < rgb.Length; i += 3) { rgb[i] = bgrBytes[i + 2]; rgb[i + 1] = bgrBytes[i + 1]; rgb[i + 2] = bgrBytes[i]; }
        return new PdfWriter.Page(rgb, w, h);
    }

    /// <summary>Writes pages as one PDF with a unique timestamped name in the output folder. Returns the path.</summary>
    public static string SavePdf(IReadOnlyList<PdfWriter.Page> pages, Preferences prefs, string title)
    {
        DateTime time = DateTime.Now;
        string Automatic() => AutomaticPath(prefs, OutputNaming.FileName(time, "pdf"), time);
        string path = Automatic();
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        path = WriteAtomic(path, fs => fs.Write(PdfWriter.BuildPages(pages, title)), Automatic);
        Log.Info($"Saved {path} ({pages.Count} page(s))");
        CaptureLibrary.TrackSaved(path, LibraryKind.Pdf);
        return path;
    }

    private static string WriteAtomic(string path, Action<FileStream> write, Func<string>? nextAutomaticPath)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                write(fs);
                fs.Flush(true);
            }
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tmp, path, overwrite: nextAutomaticPath is null);
                    return path;
                }
                catch (IOException) when (nextAutomaticPath is not null && attempt < 32
                    && (File.Exists(path) || Directory.Exists(path)))
                {
                    path = nextAutomaticPath();
                }
            }
        }
        finally { if (created) File.Delete(tmp); }
    }
}
