using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;
using Windows.Media.Ocr;

internal static class Program
{
    private const string Example = "alice@example.com";

    [STAThread]
    private static void Main()
    {
        // Portable mode keeps the test's diagnostic logs out of the user's profile.
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "data"));
        var limit = checked((int)OcrEngine.MaxImageDimension);
        var tooWide = Draw(limit + 1);
        var redact = new Preferences { RedactAfterCapture = true, CopyTextAfterCapture = true };
        var failed = Process(tooWide, redact);
        Require(failed.Image is null && failed.Text is null && failed.Note?.Contains("did not save or copy", StringComparison.Ordinal) == true,
            "A failed redaction must return no image or text to the capture exporter and tell the user why.");

        var blocked = OcrService.RecognizeRoutedAsync(tooWide).GetAwaiter().GetResult();
        Require(!blocked.Attempt.Worked && blocked.Attempt.Error?.Contains("Select a smaller area", StringComparison.Ordinal) == true,
            "An over-limit read must tell the user how to retry.");

        var copyOnly = new Preferences { CopyTextAfterCapture = true };
        var copyFailed = Process(tooWide, copyOnly);
        Require(ReferenceEquals(copyFailed.Image, tooWide) && copyFailed.Text is null,
            "Without redaction enabled, a failed text copy must not discard the image.");
        Require(ReferenceEquals(Process(tooWide, new Preferences()).Image, tooWide),
            "With both options disabled, the original image must pass through.");

        var underLimit = Draw(limit);
        var success = Process(underLimit, redact);
        Require(success.Image is not null && !ReferenceEquals(success.Image, underLimit) && success.Text is null &&
            success.Note?.Contains("1 email", StringComparison.Ordinal) == true,
            "A capture at the limit must mask the known email and must not return the email as clipboard text. Check the Windows OCR language and engine.");
        var blank = Draw(250, "");
        var noMatch = Process(blank, redact);
        Require(ReferenceEquals(noMatch.Image, blank) && noMatch.Text is null && noMatch.Note is null,
            "A successful read with no sensitive text must not block the capture.");
        var frameCap = new CaptureResult(underLimit, new RectPx(0, 0, underLimit.PixelWidth, underLimit.PixelHeight), false, 0, 1);
        var checkedFrame = IntervalCapture.PrepareFrameAsync(frameCap, redact).GetAwaiter().GetResult();
        Require(!ReferenceEquals(checkedFrame.Image, underLimit),
            "Interval still and animation sinks must receive redacted pixels, not the source.");
        bool intervalRefused = false;
        try
        {
            var tooWideFrame = frameCap with { Image = tooWide };
            IntervalCapture.PrepareFrameAsync(tooWideFrame, redact).GetAwaiter().GetResult();
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("did not save or copy", StringComparison.Ordinal))
        { intervalRefused = true; }
        Require(intervalRefused, "An unchecked interval frame must not reach either output sink.");
        TestScheduledStill(tooWide, underLimit, redact);
        string refusedReview = EditorWindow.OpenRecordingFrameAsync(tooWide, () => redact,
            () => throw new InvalidOperationException("Unexpected persistence"),
            (_, _, _) => throw new InvalidOperationException("Unexpected notification"), CancellationToken.None)
            .GetAwaiter().GetResult();
        Require(refusedReview.Contains("did not open the editor or save or copy", StringComparison.Ordinal),
            "A recording frame whose sensitive-text check fails must not reach the still editor.");
        OcrService.ReleaseEngine();
        Console.WriteLine("Offscreen OCR and still/interval/scheduled redaction checks passed.");
    }

    private static void TestScheduledStill(BitmapSource tooWide, BitmapSource underLimit, Preferences redact)
    {
        int writes = 0;
        BitmapSource? written = null;
        string Save(BitmapSource image, Preferences _, string? explicitPath)
        {
            Require(explicitPath is null, "Scheduled stills use the safe automatic filename.");
            writes++; written = image;
            return "synthetic.png";
        }
        var refused = ScheduledStillWindow.SaveCheckedAsync(tooWide, redact, () => true, Save).GetAwaiter().GetResult();
        Require(refused.Path is null && refused.Status.Contains("did not save", StringComparison.Ordinal) && writes == 0,
            "A scheduled still with a failed redaction must never reach the saver.");

        var interruptedBefore = ScheduledStillWindow.SaveCheckedAsync(underLimit, redact, () => false, Save).GetAwaiter().GetResult();
        Require(interruptedBefore.Path is null && writes == 0, "A cancelled, locked or suspended run must not start saving.");

        int boundary = 0;
        var interruptedDuring = ScheduledStillWindow.SaveCheckedAsync(underLimit, redact, () => ++boundary == 1, Save).GetAwaiter().GetResult();
        Require(interruptedDuring.Path is null && boundary == 2 && writes == 0,
            "A desktop or cancellation event during OCR must also stop the write.");

        var success = ScheduledStillWindow.SaveCheckedAsync(underLimit, redact, () => true, Save).GetAwaiter().GetResult();
        Require(success.Path == "synthetic.png" && writes == 1 && written is not null && !ReferenceEquals(underLimit, written),
            "Only successfully masked pixels reach the scheduled still output once.");

        try
        {
            ScheduledStillWindow.SaveCheckedAsync(underLimit, new Preferences(), () => true,
                (_, _, _) => throw new IOException("Synthetic output failure")).GetAwaiter().GetResult();
            throw new InvalidOperationException("A failed output must not report success.");
        }
        catch (IOException ex) when (ex.Message == "Synthetic output failure") { }
    }

    private static (BitmapSource? Image, string? Text, string? Note) Process(BitmapSource image, Preferences prefs)
        => ModeRouter.ApplyCapturePostProcessAsync(image, prefs).GetAwaiter().GetResult();

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }

    private static BitmapSource Draw(int width, string label = Example)
    {
        const int height = 98;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 0, width, height));
            if (label.Length > 0)
            {
                var text = new FormattedText(label, CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 24, Brushes.Black, 1);
                dc.DrawText(text, new Point(4, 4));
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(v);
        bitmap.Freeze();
        return bitmap;
    }
}
