using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Native;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativeMethods.POINT point);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            RunOffscreenChecks();
            return 0;
        }
        if (args is not ["--synthetic-fixtures"])
        {
            Console.Error.WriteLine("Use no arguments for offscreen checks, or --synthetic-fixtures on a disposable interactive Windows desktop.");
            return 2;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                await CheckOnIsolatedDesktop();
                app.Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                app.Shutdown(1);
            }
        };
        return app.Run();
    }

    private static void RunOffscreenChecks()
    {
        Require(WindowGifProbe.CanStartAtSize(260, 168)
            && !WindowGifProbe.CanStartAtSize(0, 168) && !WindowGifProbe.CanStartAtSize(260, 541),
            "The fixed-size probe must reject dimensions outside its bounds.");
        Require(WgcCapture.CreateItemForWindow(IntPtr.Zero) is null,
            "Zero is not a window or a request to fall back to a monitor.");
        var path = Path.Combine(Path.GetTempPath(), "Snipit-probe-" + Guid.NewGuid().ToString("N") + ".gif");
        var hidden = Fixture(10, 10, Brushes.Red);
        try
        {
            var hiddenHwnd = new WindowInteropHelper(hidden).EnsureHandle(); // Never show or focus a window.
            foreach (var rejected in new[] { IntPtr.Zero, hiddenHwnd })
            {
                try
                {
                    using var probe = WindowGifProbe.Start(rejected, path);
                    throw new InvalidOperationException("An absent or hidden target unexpectedly started capture.");
                }
                catch (ArgumentException) { }
            }
            Require(!File.Exists(path) && !File.Exists(path + ".partial"),
                "Rejecting a target must not create any output.");
        }
        finally { hidden.Close(); }
        Console.WriteLine("Offscreen target rejection and size bounds verified; no window or desktop was captured.");
    }

    private static Window Fixture(double left, double top, Brush brush) => new()
    {
        Title = "Snipit synthetic fixture",
        ShowActivated = false, ShowInTaskbar = false,
        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
        Left = left, Top = top, Width = 240, Height = 150, Background = brush,
    };

    private static async Task CheckOnIsolatedDesktop()
    {
        Require(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && RuntimeInformation.OSArchitecture == Architecture.X64,
            "This proof requires Windows 11 x64.");
        Require(WgcCapture.IsSupported, "Windows Graphics Capture is not available in this session.");
        Rect desk = SystemParameters.WorkArea;
        Require(desk.Width >= 680 && desk.Height >= 360, "The isolated desktop is too small for nonoverlapping fixture positions.");
        var scratch = Directory.CreateTempSubdirectory("snipit-hwnd-probe-");
        var target = Fixture(desk.Left + 32, desk.Top + 50, Brushes.Red);
        var cover = Fixture(desk.Left + 342, desk.Top + 85, Brushes.Magenta);
        bool targetClosed = false;
        try
        {
            target.Show();
            await Task.Delay(250);
            var hwnd = new WindowInteropHelper(target).Handle;
            var oldBounds = WindowEnumerator.FrameOf(hwnd);
            Require(!oldBounds.IsEmpty, "The chosen fixture has no desktop bounds.");
            string output = Path.Combine(scratch.FullName, "selected-window.gif");
            (int Width, int Height) size;
            using (var probe = WindowGifProbe.Start(hwnd, output))
            {
                size = probe.Dimensions;
                int first = await WaitForColor(probe, 0, Colors.Red, "uncovered initial window");
                Require(!File.Exists(output), "A recording was exposed before the chosen window closed.");

                await Task.Delay(150); // Leave one full sample interval before the fixture changes again.
                target.Left = cover.Left; target.Top = cover.Top; target.Background = Brushes.Lime;
                await Task.Delay(180);
                var moved = WindowEnumerator.FrameOf(hwnd);
                Require(!moved.IsEmpty && moved.Intersect(oldBounds).IsEmpty,
                    "The target did not move away from its initial desktop rectangle.");
                int second = await WaitForColor(probe, first, Colors.Lime, "same HWND after a nonoverlapping move");

                cover.Topmost = true; cover.Show();
                await Task.Delay(250);
                IntPtr coverHandle = new WindowInteropHelper(cover).Handle;
                var coverBounds = WindowEnumerator.FrameOf(coverHandle);
                var center = new NativeMethods.POINT { X = moved.X + moved.Width / 2, Y = moved.Y + moved.Height / 2 };
                Require(coverBounds.Intersect(moved) == moved && WindowFromPoint(center) == coverHandle,
                    "The synthetic cover did not fully occlude the chosen window.");
                target.Background = Brushes.Blue;
                await WaitForColor(probe, second, Colors.Blue, "chosen content changed while fully occluded");
                Require(WindowFromPoint(center) == coverHandle && !File.Exists(output),
                    "The cover must still be above the target, and the recording must still be temporary.");

                target.Close();
                targetClosed = true;
                await WaitForEnd(probe);
                Require(await probe.Ended == WindowGifProbe.End.TargetClosed,
                    "Closing the chosen HWND must stop the recording without selecting another window or monitor.");
                Console.WriteLine("Target close stopped capture while the occluding window stayed open.");
            }

            Require(File.Exists(output) && !File.Exists(output + ".partial"),
                "A closed target must produce one finalized, decodable file without a partial file.");
            var gif = new GifBitmapDecoder(new Uri(output), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            byte[] marker = new byte[4];
            var stages = new List<Color>();
            foreach (var frame in gif.Frames)
            {
                Require((frame.PixelWidth, frame.PixelHeight) == size, "GIF dimensions are not the chosen window dimensions.");
                var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                int x = frame.PixelWidth / 2, y = frame.PixelHeight / 2;
                converted.CopyPixels(new Int32Rect(x, y, 1, 1), marker, 4, 0);
                Color color = Color.FromRgb(marker[2], marker[1], marker[0]);
                Require(color == Colors.Red || color == Colors.Lime || color == Colors.Blue,
                    $"An unrelated center pixel entered the GIF: {color}.");
                if (stages.Count == 0 || stages[^1] != color) stages.Add(color);
            }
            Require(stages.SequenceEqual([Colors.Red, Colors.Lime, Colors.Blue]),
                "The decoded GIF does not contain the source-only move and occlusion stages in order.");
            Console.WriteLine($"Final GIF verified: {gif.Frames.Count} target-only frames, {size.Width}x{size.Height}, SHA-256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(output)))}.");
        }
        finally
        {
            if (!targetClosed) target.Close();
            cover.Close();
            scratch.Delete(recursive: true);
        }
    }

    private static async Task WaitForEnd(WindowGifProbe probe)
    {
        if (await Task.WhenAny(probe.Ended, Task.Delay(TimeSpan.FromSeconds(5))) != probe.Ended)
            probe.TimeOut();
    }

    private static async Task<int> WaitForColor(WindowGifProbe probe, int after, Color expected, string stage)
    {
        for (int retry = 0; retry < 60; retry++)
        {
            if (probe.Ended.IsCompleted) throw new InvalidOperationException($"Stopped at {stage}: {await probe.Ended}. {probe.Fault}");
            var mark = probe.LastFrame;
            if (mark.Count > after && mark.Color == expected)
            {
                Console.WriteLine($"Frame {mark.Count}: {stage}; marker {expected}.");
                return mark.Count;
            }
            await Task.Delay(100);
        }
        probe.TimeOut();
        throw new TimeoutException($"No frame with marker {expected} during {stage}. Last: {probe.LastFrame}.");
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
