using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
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
/// <remarks>
/// The engine is created on the first read, never at startup, and released again after
/// <see cref="IdleTimeout"/> without work: Snipit lives in the tray for days, and a WinRT OCR
/// engine holds a language model and worker threads for as long as it exists. A read that
/// arrives while the idle timer is running keeps the same engine, so the common case (capture,
/// read, capture again) pays for creation once.
/// </remarks>
internal static class OcrService
{
    /// <summary>How long the engine is kept after its last read, before it is released.</summary>
    public static TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The engine the user picked in Settings. Set at start and on each Settings save.</summary>
    public static OcrEngineKind RequestedEngine { get; set; } = OcrEngineKind.WindowsOcr;

    /// <summary>The user-set LensText folder from Settings. Empty = the bundled and program folders only.</summary>
    public static string LensTextFolder { get; set; } = "";

    private static readonly object Gate = new();
    private static OcrEngine? _engine;
    private static System.Threading.Timer? _idleTimer;

    /// <summary>Whether an engine is currently alive (for tests and diagnostics).</summary>
    public static bool EngineAlive
    {
        get { lock (Gate) return _engine is not null; }
    }

    /// <summary>Releases the engines now (called on exit, and by the idle timer).</summary>
    public static void ReleaseEngine()
    {
        lock (Gate)
        {
            _idleTimer?.Dispose();
            _idleTimer = null;
            _engine = null;
        }
        LensTextEngineHost.Release();
    }

    /// <summary>The lazily created engine, or null when no OCR language is installed.</summary>
    private static OcrEngine? Engine()
    {
        lock (Gate)
        {
            _idleTimer?.Dispose();
            _idleTimer = null;
            _engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
            if (_engine is not null)
            {
                var timeout = IdleTimeout;
                _idleTimer = new System.Threading.Timer(_ => ReleaseEngine(), null, timeout, Timeout.InfiniteTimeSpan);
            }
            return _engine;
        }
    }

    public static async Task<(string? Text, string? Error)> RecognizeAsync(BitmapSource image)
    {
        var (words, error) = await RecognizeWordsAsync(image);
        return words is null ? (null, error) : (OcrText.Assemble(words), null);
    }

    /// <summary>
    /// One routed read: the engine from Settings runs, and a LensText
    /// failure falls back to Windows OCR for this capture. The outcome
    /// names the engine that read the capture, so the caller can show it.
    /// </summary>
    public static async Task<OcrOutcome> RecognizeRoutedAsync(BitmapSource image)
    {
        var requested = RequestedEngine;
        string lensFolder = LensTextFolder;
        return await OcrRouter.RouteAsync(requested,
            () => Task.Run(() => RecognizeLensTextWords(image, lensFolder)),
            () => RecognizeWindowsWordsAsync(image));
    }

    /// <summary>
    /// Recognised words with their boxes in the pixel space of <paramref name="image"/>.
    /// Small captures are read at an integer upscale (<see cref="OcrScale"/>) and the boxes
    /// are mapped back, so callers always work in the capture's own coordinates.
    /// </summary>
    public static async Task<(IReadOnlyList<Core.OcrWord>? Words, string? Error)> RecognizeWordsAsync(BitmapSource image)
    {
        var outcome = await RecognizeRoutedAsync(image);
        return (outcome.Attempt.Words, outcome.Attempt.Error);
    }

    /// <summary>The LensText read: the capture as straight RGBA, in its own pixels.</summary>
    private static OcrAttempt RecognizeLensTextWords(BitmapSource image, string lensFolder)
    {
        var src = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
        var bgra = new byte[stride * h];
        src.CopyPixels(bgra, stride, 0);
        var rgba = new byte[bgra.Length];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = 0xFF;   // Straight alpha: the capture is opaque.
        }
        return LensTextEngineHost.RecognizeRgba(rgba, w, h, lensFolder);
    }

    private static async Task<OcrAttempt> RecognizeWindowsWordsAsync(BitmapSource image)
    {
        var (words, error) = await RecognizeWindowsWordsCoreAsync(image);
        return words is null ? OcrAttempt.Fail(error ?? "Windows OCR is unavailable.") : OcrAttempt.Ok(words);
    }

    private static async Task<(IReadOnlyList<Core.OcrWord>? Words, string? Error)> RecognizeWindowsWordsCoreAsync(BitmapSource image)
    {
        var engine = Engine();
        if (engine is null)
            return (null, "No OCR language is installed. Add one under Windows Settings → Language, then try again.");

        var (width, height, factor) = OcrScale.Plan(image.PixelWidth, image.PixelHeight);
        if (Math.Max(width, height) > OcrEngine.MaxImageDimension)
            return (null, "This capture is too large for Windows OCR. Select a smaller area and try again.");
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
        using Windows.Graphics.Imaging.SoftwareBitmap software = await decoder.GetSoftwareBitmapAsync();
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
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
