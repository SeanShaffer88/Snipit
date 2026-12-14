using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;
using Snipit.Native;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

/// <summary>One fixed-size WINDOW capture item. An intentionally test-only GIF path, never the product recorder.</summary>
internal sealed class WindowGifProbe : IDisposable
{
    internal enum End { TargetClosed, SizeChanged, FrameFailed, TimedOut, Abandoned }
    internal readonly record struct FrameMark(int Count, Color Color);

    private readonly GraphicsCaptureItem _item;
    private readonly (IDirect3DDevice Device, IntPtr D3d, IntPtr Context) _device;
    private readonly string _path;
    private readonly string _temp;
    private readonly SizeInt32 _size;
    private readonly object _frameGate = new();
    private readonly TaskCompletionSource<End> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private FileStream? _file;
    private GifWriter? _gif;
    private TimeSpan? _last;
    private FrameMark _frame;
    private string? _fault;
    private bool _disposed;

    internal Task<End> Ended => _end.Task;
    internal FrameMark LastFrame { get { lock (_frameGate) return _frame; } }
    internal string? Fault { get { lock (_frameGate) return _fault; } }
    internal (int Width, int Height) Dimensions => (_size.Width, _size.Height);

    internal static bool CanStartAtSize(int width, int height) => width is >= 16 and <= 960 && height is >= 16 and <= 540;

    private WindowGifProbe(GraphicsCaptureItem item, SizeInt32 size, (IDirect3DDevice, IntPtr, IntPtr) device, string path)
    {
        _item = item; _size = size; _device = device; _path = path; _temp = path + ".partial";
    }

    internal static WindowGifProbe Start(IntPtr chosenWindow, string path)
    {
        if (chosenWindow == IntPtr.Zero || !NativeMethods.IsWindowVisible(chosenWindow) || NativeMethods.IsIconic(chosenWindow))
            throw new ArgumentException("Choose one visible, non-minimized window.", nameof(chosenWindow));
        uint thread = NativeMethods.GetWindowThreadProcessId(chosenWindow, out uint process);
        if (thread == 0 || process == 0)
            throw new ArgumentException("The chosen window is gone.", nameof(chosenWindow));

        var item = WgcCapture.CreateItemForWindow(chosenWindow)
            ?? throw new InvalidOperationException("Windows could not capture the chosen window. No monitor was selected.");
        // Reject a handle whose owning process/thread changed between selection and binding.
        if (NativeMethods.GetWindowThreadProcessId(chosenWindow, out uint actual) != thread || actual != process)
            throw new InvalidOperationException("The chosen window changed before capture could start.");
        SizeInt32 size = item.Size;
        if (!CanStartAtSize(size.Width, size.Height))
            throw new InvalidOperationException("The window dimensions exceed the bounds of this prototype.");

        var device = WgcCapture.CreateDevice() ?? throw new InvalidOperationException("No Windows capture device.");
        var probe = new WindowGifProbe(item, size, device, path);
        try
        {
            probe._item.Closed += probe.OnClosed;
            probe._pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            probe._session = probe._pool.CreateCaptureSession(item);
            probe._session.IsCursorCaptureEnabled = false;
            probe._pool.FrameArrived += probe.OnFrame;
            probe._session.StartCapture();
            return probe;
        }
        catch
        {
            probe.Dispose();
            throw;
        }
    }

    private void OnClosed(GraphicsCaptureItem sender, object args) =>
        _end.TrySetResult(End.TargetClosed); // Never block or dispose WinRT on its callback thread.

    private void OnFrame(Direct3D11CaptureFramePool sender, object args)
    {
        lock (_frameGate)
        {
            if (_end.Task.IsCompleted) return;
            try
            {
                using var frame = sender.TryGetNextFrame();
                if (frame is null) return;
                SizeInt32 content = frame.ContentSize;
                if (content.Width != _size.Width || content.Height != _size.Height)
                {
                    _end.TrySetResult(End.SizeChanged); // Never read undefined margins from the old surface.
                    return;
                }
                if (_last is { } previous && frame.SystemRelativeTime - previous < TimeSpan.FromMilliseconds(100)) return;

                // Use the WinRT copy for this proof; the legacy monitor staging path is separate.
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                using var copy = SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore)
                    .AsTask(timeout.Token).GetAwaiter().GetResult();
                if (copy.PixelWidth != _size.Width || copy.PixelHeight != _size.Height || copy.BitmapPixelFormat != BitmapPixelFormat.Bgra8)
                    throw new InvalidOperationException("The chosen window surface had unexpected dimensions or format.");
                var pixels = new byte[_size.Width * _size.Height * 4];
                copy.CopyToBuffer(pixels.AsBuffer());
                if (_end.Task.IsCompleted) return;
                var bmp = BitmapSource.Create(_size.Width, _size.Height, 96, 96, PixelFormats.Bgra32, null, pixels, _size.Width * 4);
                var indexed = new FormatConvertedBitmap(bmp, PixelFormats.Indexed8, BitmapPalettes.Halftone256, 0);
                var indices = new byte[_size.Width * _size.Height];
                indexed.CopyPixels(indices, _size.Width, 0);
                if (_gif is null)
                {
                    _file = new FileStream(_temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    _gif = new GifWriter(_file, _size.Width, _size.Height, AnimatedGifSink.PaletteRgb());
                }
                ushort delay = _last is { } last ? (ushort)Math.Clamp((int)(frame.SystemRelativeTime - last).TotalMilliseconds / 10, 2, 100) : (ushort)10;
                _gif.AddFrame(indices, delay);
                _last = frame.SystemRelativeTime;
                int i = (_size.Height / 2 * _size.Width + _size.Width / 2) * 4;
                _frame = new FrameMark(_frame.Count + 1, Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]));
            }
            catch (Exception ex)
            {
                _fault = ex.Message;
                _end.TrySetResult(End.FrameFailed);
            }
        }
    }

    internal void TimeOut() => _end.TrySetResult(End.TimedOut);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _end.TrySetResult(End.Abandoned);
        bool finalized = false;
        try
        {
            try
            {
                // Wait for an in-flight frame. Do not hold this gate while stopping WinRT.
                lock (_frameGate)
                {
                    try { _gif?.Dispose(); }
                    finally { _file?.Dispose(); }
                }
            }
            finally
            {
                try
                {
                    _item.Closed -= OnClosed;
                    if (_pool is not null) _pool.FrameArrived -= OnFrame;
                    _session?.Dispose();
                }
                finally
                {
                    try { _pool?.Dispose(); }
                    finally
                    {
                            try { _device.Device.Dispose(); }
                        finally
                        {
                            if (_device.Context != IntPtr.Zero) Marshal.Release(_device.Context);
                            if (_device.D3d != IntPtr.Zero) Marshal.Release(_device.D3d);
                        }
                    }
                }
            }

            if (_file is not null && _end.Task.Result == End.TargetClosed && _frame.Count > 0 && _fault is null)
            {
                File.Move(_temp, _path, overwrite: false);
                finalized = true;
            }
        }
        finally
        {
            if (_file is not null && !finalized) File.Delete(_temp);
        }
    }
}
