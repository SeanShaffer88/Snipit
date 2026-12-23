using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;
using Snipit.Native;

internal static partial class Program
{
    private const int ScrollWidth = 400, ScrollViewportHeight = 240, ScrollContentHeight = 960;
    private const string ScrollFixtureId = "SnipitSyntheticScrollFixture";
    private static byte[] ScrollFixturePixels()
    {
        var source = new byte[ScrollWidth * ScrollContentHeight * 4];
        for (int y = 0; y < ScrollContentHeight; y++)
        for (int x = 0; x < ScrollWidth; x++)
        {
            int i = (y * ScrollWidth + x) * 4;
            source[i] = (byte)((y * 31 + x * 3) & 255);
            source[i + 1] = (byte)((y / 256 * 53 + x * 7) & 255);
            source[i + 2] = (byte)((y * 9 + x / 2) & 255);
            source[i + 3] = 255;
        }
        return source;
    }

    // Separate target process; UI Automation crosses process boundaries just as it does for an ordinary app.
    private static void RunScrollingTarget(bool bar)
    {
        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DpiPerMonitorV2);
        var bitmap = BitmapSource.Create(ScrollWidth, ScrollContentHeight, 96, 96, PixelFormats.Bgra32, null, ScrollFixturePixels(), ScrollWidth * 4);
        var image = new Image { Source = bitmap, Width = ScrollWidth, Height = ScrollContentHeight, Stretch = Stretch.None };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        double outerWidth = ScrollWidth + (bar ? SystemParameters.VerticalScrollBarWidth : 0);
        var scroll = new ScrollViewer
        {
            Content = image, Width = outerWidth, Height = ScrollViewportHeight, CanContentScroll = false,
            VerticalScrollBarVisibility = bar ? ScrollBarVisibility.Visible : ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(scroll, ScrollFixtureId);
        var window = new Window
        {
            Title = ScrollFixtureId, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 100, Width = outerWidth,
            Height = ScrollViewportHeight, Content = scroll, Topmost = true, UseLayoutRounding = true,
        };
        window.Loaded += (_, _) => scroll.ScrollToVerticalOffset(130);
        new Application().Run(window);
    }

    // Opt-in desktop test: run only in an isolated, interactive 100%-DPI Windows lab.
    // A known non-repeating bitmap fills a real pane. Compare every pixel, followed by
    // scroll restoration after success and cancellation, with and without a visible scrollbar.
    private static int TestScrollingVisible()
    {
        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DpiPerMonitorV2);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                using var uia = new UiaWorker();
                foreach (string mode in new[] { "hidden", "bar" })
                {
                    using var target = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--scrolling-target " + mode)
                    { UseShellExecute = false, CreateNoWindow = true }) ?? throw new InvalidOperationException("Could not start fixture.");
                    try
                    {
                        AutomationElement? el = null;
                        for (int attempt = 0; attempt < 30 && el is null; attempt++)
                        {
                            await Task.Delay(300);
                            if (target.HasExited) throw new InvalidOperationException("Scrolling fixture exited early.");
                            el = await uia.RunAsync(() =>
                                AutomationElement.RootElement.FindFirst(TreeScope.Children,
                                    new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, target.Id),
                                        new PropertyCondition(AutomationElement.NameProperty, ScrollFixtureId)))
                                ?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, ScrollFixtureId)))
                                .WaitAsync(TimeSpan.FromSeconds(3));
                        }
                        Require(el is not null, "Could not locate the independent UIA scroll pane.");
                        await Task.Delay(600);
                        var pane = await uia.RunAsync(() =>
                        {
                            var bounds = el!.Current.BoundingRectangle;
                            var sp = (ScrollPattern)el.GetCurrentPattern(ScrollPattern.Pattern);
                            return (Rect: RectPx.FromLtrb((int)bounds.Left, (int)bounds.Top, (int)bounds.Right, (int)bounds.Bottom),
                                Percent: sp.Current.VerticalScrollPercent);
                        }).WaitAsync(TimeSpan.FromSeconds(3));
                        Require(pane.Percent > 0 && pane.Percent < 100 && pane.Rect.Height == ScrollViewportHeight, "The test requires a scrolled 100%-DPI pane.");
                        var monitors = MonitorEnumerator.Refresh(log: false);
                        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                        var (capture, note) = await ScrollCapture.CaptureAsync(el!, pane.Rect, uia, monitors, 0, deadline.Token);
                        Require(note is null, "UIA path did not prove full vertical range.");
                        Require(capture.Image.PixelWidth == ScrollWidth && capture.Image.PixelHeight == ScrollContentHeight,
                            $"Unexpected full dimensions ({mode}): {capture.Image.PixelWidth}x{capture.Image.PixelHeight}.");
                        byte[] reference = ScrollFixturePixels(), actual = new byte[reference.Length];
                        capture.Image.CopyPixels(actual, ScrollWidth * 4, 0);
                        Require(actual.SequenceEqual(reference), $"Captured pixels differ from synthetic content ({mode}).");
                        await Task.Delay(300);
                        double after = await uia.RunAsync(() => ((ScrollPattern)el!.GetCurrentPattern(ScrollPattern.Pattern)).Current.VerticalScrollPercent).WaitAsync(TimeSpan.FromSeconds(3));
                        Require(Math.Abs(after - pane.Percent) < 0.2, "Original UIA scroll position was not restored.");
                        using var cancel = new CancellationTokenSource(400);
                        bool cancelled = false;
                        try { await ScrollCapture.CaptureAsync(el!, pane.Rect, uia, monitors, 0, cancel.Token); }
                        catch (OperationCanceledException) { cancelled = true; }
                        Require(cancelled, "Cancel did not stop the native scroll capture.");
                        await Task.Delay(300);
                        after = await uia.RunAsync(() => ((ScrollPattern)el!.GetCurrentPattern(ScrollPattern.Pattern)).Current.VerticalScrollPercent).WaitAsync(TimeSpan.FromSeconds(3));
                        Require(Math.Abs(after - pane.Percent) < 0.2, "Cancelled scroll did not restore the original position.");
                        Console.WriteLine($"Native UIA ({mode}): {ScrollWidth}x{ScrollContentHeight}, every BGRA pixel matches, original scroll restored after completion and cancellation.");
                    }
                    finally
                    {
                        if (!target.HasExited)
                        {
                            target.CloseMainWindow();
                            if (!target.WaitForExit(5000)) { target.Kill(); target.WaitForExit(); }
                        }
                    }
                }
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        };
        app.Run();
        return result;
    }
}
