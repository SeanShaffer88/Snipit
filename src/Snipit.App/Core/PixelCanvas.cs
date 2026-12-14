using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.Imaging;
using Snipit.Core;

namespace Snipit;

/// <summary>Deep-copies only the selected recording frame and composes into an owned output canvas.</summary>
internal sealed class PixelCanvas : IDisposable
{
    private readonly object _copyGate = new();
    private readonly CancellationTokenSource _stop = new();
    private int _stopping;
    private byte[]? _source;

    public void RequestStop()
    {
        if (Interlocked.Exchange(ref _stopping, 1) == 0) _stop.Cancel();
    }

    public byte[]? Compose(WgcStream stream, Direct3D11CaptureFrame frame, RectPx? crop,
        WebcamCapture? webcam, WebcamOptions? opts, out int width, out int height, byte[]? reuse = null)
    {
        width = 0; height = 0;
        lock (_copyGate)
        {
            if (Volatile.Read(ref _stopping) != 0) return null;
            var layout = RecordingBgraLayout.Create(stream.Size.Width, stream.Size.Height);
            if (frame.ContentSize.Width != layout.Width || frame.ContentSize.Height != layout.Height)
                throw new InvalidDataException("The selected recording frame changed size.");
            var area = layout.ResolveCrop(crop);
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            budget.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                // The projected WinRT API operates on the original WGC surface;
                // it does not need the rejected legacy DXGI COM query.
                using var bitmap = SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore)
                    .AsTask(budget.Token).GetAwaiter().GetResult();
                if (Volatile.Read(ref _stopping) != 0) return null;
                if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8
                    || bitmap.PixelWidth != layout.Width || bitmap.PixelHeight != layout.Height)
                    throw new InvalidDataException("The recording surface did not yield the expected BGRA frame.");
                // The paired monitor proof and odd-width software tests cover
                // tight, top-down rows. Never interpret unverified padding.
                using (var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read))
                {
                    var plane = buffer.GetPlaneDescription(0);
                    layout.RequirePackedPlane(plane.Width, plane.Height, plane.StartIndex, plane.Stride);
                }

                _source ??= new byte[layout.ByteCount];
                bitmap.CopyToBuffer(_source.AsBuffer());
            }
            catch (OperationCanceledException) when (Volatile.Read(ref _stopping) != 0) { return null; }
            catch (OperationCanceledException ex)
            {
                throw new TimeoutException("The selected recording frame could not be copied in time.", ex);
            }

            int stride = checked(area.Width * 4);
            int length = checked(stride * area.Height);
            var dst = reuse is not null && reuse.Length == length ? reuse : new byte[length];
            PixelBlit.Copy(_source, layout.Stride, area.X, area.Y, dst, stride, 0, 0, area.Width, area.Height);
            if (webcam is not null && webcam.TryGetLatest(out var cam, out int camW, out int camH))
            {
                var corner = opts is null ? PipCorner.BottomRight : PipLayout.ParseCorner(opts.Corner);
                var dest = PipLayout.DestRect(area.Width, area.Height, camW, camH, corner);
                if (!dest.IsEmpty)
                    PixelBlit.ScaleCopy(cam, camW * 4, camW, camH, dst, stride, dest.X, dest.Y, dest.Width, dest.Height,
                        opts?.Mirrored == true, opts?.Round == true);
            }
            width = area.Width; height = area.Height;
            return dst;
        }
    }

    public void Dispose()
    {
        RequestStop();
        lock (_copyGate)
        {
            _source = null;
            _stop.Dispose();
        }
    }
}
