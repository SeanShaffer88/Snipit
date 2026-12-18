using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;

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
                window = new RecordingReviewWindow(input, ffmpeg, _ => { }, path => exportNotification = path)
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
                bool ShowedGreen()
                {
                    if (still.Source is not BitmapSource frame) return false;
                    var pixel = new byte[3];
                    new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0)
                        .CopyPixels(new Int32Rect(frame.PixelWidth / 2, frame.PixelHeight / 2, 1, 1), pixel, 3, 0);
                    return pixel[0] < 25 && pixel[1] > 100 && pixel[2] < 25;
                }
                for (int n = 0; n < 90 && !ShowedGreen(); n++) await Task.Delay(80);
                Require(ShowedGreen(), "The paused image must update to show the green frame at 1.5 seconds.");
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
