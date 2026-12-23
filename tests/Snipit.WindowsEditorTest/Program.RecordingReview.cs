using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;

internal static partial class Program
{
    // Opt-in native proof. All input is a generated synthetic fixture supplied by the caller.
    private static int TestRecordingReview(string input, string silentInput, string ffmpeg, string outputFolder, bool visible)
    {
        Directory.CreateDirectory(outputFolder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int result = 1;
        app.Startup += async (_, _) =>
        {
            RecordingReviewWindow? window = null;
            try
            {
                string originalHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(input)));
                string trimmed = Path.Combine(outputFolder, "trimmed.mp4");
                string silent = Path.Combine(outputFolder, "silent-trimmed.mp4");
                string collision = Path.Combine(outputFolder, "existing.mp4");
                string cancelled = Path.Combine(outputFolder, "cancelled.mp4");
                string? exportNotification = null;
                var prefs = new Preferences { OutputFolder = outputFolder, CopyTextAfterCapture = true };
                window = new RecordingReviewWindow(input, ffmpeg, _ => { }, path => exportNotification = path,
                    (frame, ct) => EditorWindow.OpenRecordingFrameAsync(frame, () => prefs, () => { }, (_, _, _) => { }, ct))
                {
                    ShowInTaskbar = visible, ShowActivated = visible,
                    WindowStartupLocation = visible ? WindowStartupLocation.CenterScreen : WindowStartupLocation.Manual,
                    Left = visible ? 0 : -10000, Top = visible ? 0 : -10000
                };
                window.Show();
                T Find<T>(string id) where T : DependencyObject
                {
                    var queue = new Queue<DependencyObject>();
                    queue.Enqueue(window);
                    while (queue.TryDequeue(out var current))
                    {
                        if (current is T match && AutomationProperties.GetAutomationId(match) == id) return match;
                        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(current); i++)
                            queue.Enqueue(VisualTreeHelper.GetChild(current, i));
                    }
                    throw new InvalidOperationException("No control: " + id);
                }
                var position = Find<Slider>("ReviewPosition");
                var start = Find<Button>("ReviewSetStart");
                var end = Find<Button>("ReviewSetEnd");
                var save = Find<Button>("ReviewExport");
                var edit = Find<Button>("ReviewEditFrame");
                for (int n = 0; n < 100 && !position.IsEnabled; n++) await Task.Delay(120);
                Require(position.IsEnabled && position.Maximum >= 2.8, "Windows should open the synthetic recording and expose its timeline.");
                Require(!save.IsEnabled && !start.Equals(end), "Unchanged selection cannot export.");
                position.Value = 1.0;
                start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                position.Value = 1.05;
                Require(!end.IsEnabled, "A range shorter than 0.1 second is rejected.");
                position.Value = 2.0;
                end.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(save.IsEnabled, "Marking start and end enables export.");
                position.Value = 1.5;
                var still = Find<Image>("ReviewPausedFrame");
                bool IsGreen(BitmapSource? frame)
                {
                    if (frame is null) return false;
                    var pixel = new byte[3];
                    new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0)
                        .CopyPixels(new Int32Rect(frame.PixelWidth / 2, frame.PixelHeight / 2, 1, 1), pixel, 3, 0);
                    return pixel[0] < 25 && pixel[1] > 100 && pixel[2] < 25;
                }
                for (int n = 0; n < 90 && !edit.IsEnabled; n++) await Task.Delay(80);
                var preview = still.Source as BitmapSource;
                Require(IsGreen(preview), "The paused image must update to show the green frame at 1.5 seconds.");
                Require(preview!.PixelWidth == 640 && preview.PixelHeight == 360 && edit.IsEnabled,
                    "The paused preview should be smaller than the source and ready for editing.");
                edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                EditorWindow? editor = null;
                for (int n = 0; n < 100 && editor is null; n++)
                {
                    editor = app.Windows.OfType<EditorWindow>().SingleOrDefault();
                    if (editor is null) await Task.Delay(80);
                }
                Require(editor is not null, "Clicking Edit this frame should open the real screenshot editor.");
                Require(editor!.ActualWidth <= SystemParameters.WorkArea.Width + 1 && editor.ActualHeight <= SystemParameters.WorkArea.Height + 1,
                    "The frame editor should fit the desktop work area on first open.");
                static IEnumerable<DependencyObject> Visuals(DependencyObject parent)
                {
                    yield return parent;
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                        foreach (var child in Visuals(VisualTreeHelper.GetChild(parent, i))) yield return child;
                }
                var full = Visuals(editor!).OfType<Image>().Select(image => image.Source).OfType<BitmapSource>()
                    .SingleOrDefault(bitmap => bitmap.PixelWidth == 960 && bitmap.PixelHeight == 540);
                Require(full is not null && IsGreen(full), "The editor should display the same frame at 960 x 540, not the 640 x 360 preview.");
                Require(!Directory.EnumerateFiles(outputFolder).Any()
                    && Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(input))) == originalHash,
                    "Opening the editor must not save an image or alter the recording.");
                Console.WriteLine("PASS Edit this frame: green at 1.50s in the full 960 x 540 screenshot editor; original and outputs unchanged.");
                if (visible)
                {
                    Console.WriteLine("CAPTURE full-size frame in the screenshot editor");
                    await Task.Delay(6500);
                }
                editor!.Close();
                if (visible)
                {
                    Console.WriteLine("CAPTURE verified green review at 00:01.50");
                    await Task.Delay(6500);
                }
                await window.ExportTrimmedAsync(trimmed);
                Require(exportNotification == trimmed && File.Exists(trimmed), "Review only reports success after publishing the trimmed file.");
                Require(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(input))) == originalHash, "The original must be byte-identical.");

                File.WriteAllText(collision, "keep me");
                await window.ExportTrimmedAsync(collision);
                Require(File.ReadAllText(collision) == "keep me" && exportNotification == trimmed, "An existing file must remain unchanged.");
                await RecordingClipExport.SaveAsync(ffmpeg, silentInput, silent, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), CancellationToken.None);
                using var token = new CancellationTokenSource();
                token.Cancel();
                try
                {
                    await RecordingClipExport.SaveAsync(ffmpeg, input, cancelled, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), token.Token);
                    throw new InvalidOperationException("A cancelled request should not succeed.");
                }
                catch (OperationCanceledException) { }
                Require(!File.Exists(cancelled) && !Directory.EnumerateFiles(outputFolder, ".snipit-recording-*").Any(),
                    "No partial or cancelled files can appear at the destination.");
                // A real, throttled FFmpeg process exercises cancellation after
                // encoding has begun, rather than only a pre-cancelled token.
                string activeFinal = Path.Combine(outputFolder, "active-cancel.mp4");
                using (var active = new RecordingOutput(activeFinal, gif: false))
                {
                    active.Stream.Dispose();
                    using var runningToken = new CancellationTokenSource();
                    var running = FfmpegExport.RunAsync(ffmpeg,
                        ["-nostdin", "-re", "-y", "-i", input, "-map", "0:v:0", "-c", "copy",
                         "-f", "mpegts", active.ScratchPath], runningToken.Token);
                    for (int n = 0; n < 60 && new FileInfo(active.ScratchPath).Length == 0 && !running.IsCompleted; n++)
                        await Task.Delay(50);
                    Require(!running.IsCompleted && new FileInfo(active.ScratchPath).Length > 0,
                        "The cancellation fixture must have an active writer.");
                    runningToken.Cancel();
                    try
                    {
                        await running;
                        throw new InvalidOperationException("The active encoder should be cancelled.");
                    }
                    catch (OperationCanceledException) { }
                    // Exclusive open verifies the writer released its handle before
                    // RecordingOutput removes the privately owned partial.
                    using var released = File.Open(active.ScratchPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                }
                Require(!File.Exists(activeFinal) && !Directory.EnumerateFiles(outputFolder, ".snipit-recording-*").Any(),
                    "Mid-encode cancellation must remove the partial and never publish the destination.");
                Console.WriteLine("PASS active FFmpeg cancellation: writer stopped and private partial removed.");
                Console.WriteLine("PASS Windows recording review: preview, scrub, trim, MP4 export, original kept, same-name refusal, silent recording and cancellation.");
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally
            {
                window?.Close();
                app.Shutdown();
            }
        };
        app.Run();
        return result;
    }
}
