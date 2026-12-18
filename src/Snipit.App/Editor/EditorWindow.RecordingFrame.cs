using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

internal sealed partial class EditorWindow
{
    internal static async Task<string> OpenRecordingFrameAsync(BitmapSource frame, Func<Preferences> currentPrefs,
        Action persist, Action<string, string, string?> notify, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        // A recording is not redacted; a new still must respect the current still-image policy.
        // Do not copy text, run a capture workflow, save a file, or apply a capture effect.
        var policy = new Preferences { RedactAfterCapture = currentPrefs().RedactAfterCapture };
        var (image, _, note) = await ModeRouter.ApplyCapturePostProcessAsync(frame, policy, allowTextClipboard: false);
        cancellation.ThrowIfCancellationRequested();
        if (image is null || (!policy.RedactAfterCapture && currentPrefs().RedactAfterCapture))
            return "Snipit could not check this frame for sensitive text. It did not open the editor or save or copy an image.";

        var capture = new CaptureResult(image, new RectPx(0, 0, image.PixelWidth, image.PixelHeight), false,
            image.PixelWidth * (double)image.PixelHeight / 1_000_000, 1);
        var editor = new EditorWindow(capture, new CaptureMeta("Recording frame"), 1, 0, currentPrefs, persist, notify);
        // Keep the editor controls on screen even when the review is on a small desktop.
        var workArea = SystemParameters.WorkArea;
        editor.MinWidth = Math.Min(editor.MinWidth, workArea.Width);
        editor.MinHeight = Math.Min(editor.MinHeight, workArea.Height);
        editor.Width = Math.Min(editor.Width, workArea.Width);
        editor.Height = Math.Min(editor.Height, workArea.Height);
        editor.Show();
        editor.Activate();
        return "Opened a still image in the screenshot editor. The recording is unchanged."
            + (note is null ? "" : " " + note);
    }
}
