using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Snipit;

/// <summary>
/// Text recognition with the OCR engine that ships inside Windows
/// (Windows.Media.Ocr — no package, fully offline). The engine recognises;
/// reading-order assembly lives in tested Core (<see cref="OcrText"/>),
/// sensitive-span detection in <see cref="Redactor"/>, and the rule for
/// enlarging a small capture in <see cref="OcrScale"/>.
/// Returns (null, reason) when no OCR language is installed.
/// </summary>
internal static class OcrService
{
    public static async Task<(string? Text, string? Error)> RecognizeAsync(BitmapSource image)
    {
        var (words, error) = await RecognizeWordsAsync(image);
        return words is null ? (null, error) : (OcrText.Assemble(words), null);
    }

    /// <summary>
    /// Recognised words with their boxes in the pixel space of <paramref name="image"/>.
    /// Small captures are read at an integer upscale (<see cref="OcrScale"/>) and the boxes
    /// are mapped back, so callers always work in the capture's own coordinates.
    /// </summary>
    public static async Task<(IReadOnlyList<Core.OcrWord>? Words, string? Error)> RecognizeWordsAsync(BitmapSource image)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null)
            return (null, "No OCR language is installed. Add one under Windows Settings → Language, then try again.");

        var (width, height, factor) = OcrScale.Plan(image.PixelWidth, image.PixelHeight);
        byte[] png = EncodePng(AtSize(image, width, height, factor));

        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(png);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        stream.Seek(0);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        using var software = await decoder.GetSoftwareBitmapAsync();
        var result = await engine.RecognizeAsync(software);

        var words = OcrScale.Unscale(result.Lines
            .SelectMany(l => l.Words)
            .Select(word => new Core.OcrWord(word.Text, new RectPx(
                (int)Math.Round(word.BoundingRect.X), (int)Math.Round(word.BoundingRect.Y),
                Math.Max(1, (int)Math.Round(word.BoundingRect.Width)), Math.Max(1, (int)Math.Round(word.BoundingRect.Height)))))
            .ToList(), factor);
        return (words, null);
    }

    /// <summary>
    /// The capture as the engine should see it: its own pixels, scaled by the plan's factor
    /// with WPF's smooth resampler (letter shapes stay continuous, which the engine reads
    /// better than nearest-neighbour staircases) and stamped at 96 DPI so the encoder's
    /// resolution field cannot make the pixel count misleading.
    /// </summary>
    private static BitmapSource AtSize(BitmapSource image, int width, int height, int factor)
    {
        BitmapSource source = image;
        if (factor > 1)
        {
            var scaled = new TransformedBitmap(image,
                new ScaleTransform((double)width / image.PixelWidth, (double)height / image.PixelHeight));
            source = scaled;
        }
        var fmt = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        if (source.DpiX == 96 && source.DpiY == 96) return fmt;
        int stride = fmt.PixelWidth * 4;
        var pixels = new byte[stride * fmt.PixelHeight];
        fmt.CopyPixels(pixels, stride, 0);
        var bmp = BitmapSource.Create(fmt.PixelWidth, fmt.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    private static byte[] EncodePng(BitmapSource image)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
