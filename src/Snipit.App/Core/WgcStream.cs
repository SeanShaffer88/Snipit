using System.Runtime.InteropServices;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// A live Windows.Graphics.Capture session over one monitor. Each frame is
/// handed to the FrameReady subscriber, which owns it and must dispose it.
/// Recordings include the cursor (the stills path excludes it on purpose).
/// </summary>
internal sealed class WgcStream : IDisposable
{
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly IDirect3DDevice _device;
    private readonly IntPtr _d3d, _context;
    private volatile bool _disposed;
    private readonly object _cpuCallback = new();
    private volatile bool _serializeCpuCallbacks;
    private long _frameCallbacks, _framesReceived;
    private Exception? _frameFailure;

    public SizeInt32 Size { get; }
    public long FrameCallbacks => Interlocked.Read(ref _frameCallbacks);
    public long FramesReceived => Interlocked.Read(ref _framesReceived);
    public Exception? FrameFailure => Volatile.Read(ref _frameFailure);

    public event Action<Direct3D11CaptureFrame>? FrameReady;

    private WgcStream(Direct3D11CaptureFramePool pool, GraphicsCaptureSession session, IDirect3DDevice device, IntPtr d3d, IntPtr context, SizeInt32 size)
    {
        _pool = pool; _session = session; _device = device; _d3d = d3d; _context = context; Size = size;
    }

    public static WgcStream? CreateMonitor(MonitorInfo monitor)
    {
        try
        {
            var hmon = WgcCapture.MonitorFromRect(monitor.Bounds);
            if (hmon == IntPtr.Zero) return null;
            var item = WgcCapture.CreateItemForMonitor(hmon);
            if (item is null) return null;
            var created = WgcCapture.CreateDevice();
            if (created is null) return null;
            var (device, d3d, context) = created.Value;
            var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
            var session = pool.CreateCaptureSession(item);
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                session.IsCursorCaptureEnabled = true;
            var stream = new WgcStream(pool, session, device, d3d, context, item.Size);
            pool.FrameArrived += stream.OnFrameArrived;
            return stream;
        }
        catch (Exception ex)
        {
            Log.Error("Could not create the recording capture session", ex);
            return null;
        }
    }

    /// <summary>Start the session only after its recorder can receive the first frame.</summary>
    public void StartCapture(bool serializeCpuCallbacks = false)
    {
        if (FrameReady is null) throw new InvalidOperationException("Recording has no frame receiver.");
        _serializeCpuCallbacks = serializeCpuCallbacks;
        _session.StartCapture();
    }

    // The CPU recorder unhooks its handler and requests copy cancellation
    // first. Returning here means its checked-out WGC frame has also closed.
    public void DrainCpuCallbacks()
    {
        lock (_cpuCallback) { }
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool pool, object _)
    {
        if (_serializeCpuCallbacks)
        {
            // No queue behind a slow software copy. The WGC pool normally
            // calls on its own worker; drop any overlapping callback.
            if (!Monitor.TryEnter(_cpuCallback)) return;
            try { DispatchFrame(pool); }
            finally { Monitor.Exit(_cpuCallback); }
        }
        else DispatchFrame(pool);
    }

    private void DispatchFrame(Direct3D11CaptureFramePool pool)
    {
        var handler = FrameReady;
        if (_disposed || handler is null) return;
        Interlocked.Increment(ref _frameCallbacks);
        try
        {
            var frame = pool.TryGetNextFrame();
            if (frame is null) return;
            Interlocked.Increment(ref _framesReceived);
            handler(frame);
        }
        catch (Exception ex)
        {
            if (_disposed) return;
            if (Interlocked.CompareExchange(ref _frameFailure, ex, null) is null)
                Log.Error("Recording frame processing failed", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _session.Dispose(); } catch (Exception ex) { Log.Debug("Ignored during cleanup: " + ex.Message); }
        try { _pool.Dispose(); } catch (Exception ex) { Log.Debug("Ignored during cleanup: " + ex.Message); }
        try { _device.Dispose(); } catch (Exception ex) { Log.Debug("Ignored during cleanup: " + ex.Message); }
        // The readback cache holds a staging texture + wrappers for this device;
        // it must be dropped before the device pointers are released.
        WgcCapture.ReleaseReadCache(_d3d, _context);
        if (_context != IntPtr.Zero) Marshal.Release(_context);
        if (_d3d != IntPtr.Zero) Marshal.Release(_d3d);
    }
}
