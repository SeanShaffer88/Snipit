using System.ComponentModel;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Snipit;

/// <summary>Hosts Windows Media Foundation playback in WPF without requiring Windows Media Player Legacy.</summary>
internal sealed class ClipPlaybackHost : HwndHost
{
    [ThreadStatic] private static Windows.System.DispatcherQueueController? _ownedQueue;
    private IntPtr _hwnd;
    private MediaPlayer? _player;
    private MediaSource? _source;
    private MediaComposition? _stills;
    private SpriteVisual? _backdrop;
    private Compositor? _compositor;
    private DesktopWindowTarget? _target;
    private SpriteVisual? _visual;
    private MediaPlayerSurface? _surface;
    private CompositionSurfaceBrush? _brush;
    private bool _destroyed;

    public event Action<TimeSpan>? Opened;
    public event Action? Ended;
    public event Action<string>? Failed;

    public TimeSpan Position
    {
        get => _player?.PlaybackSession.Position ?? TimeSpan.Zero;
        set { if (_player is { } player) player.PlaybackSession.Position = value; }
    }
    public void Pause() => _player?.Pause();
    public void Play()
    {
        if (_player is not { } player) return;
        player.IsMuted = false;
        player.Play();
    }

    public async Task LoadFileAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        if (_destroyed) return;
        if (_player is null) throw new InvalidOperationException("Windows could not start the video preview.");
        _source = MediaSource.CreateFromStorageFile(file);
        _player.Source = _source;
        // A paused MediaPlayer can keep showing its last decoded frame after
        // a seek. Request actual frames for the review timeline instead.
        var clip = await MediaClip.CreateFromFileAsync(file);
        if (_destroyed) return;
        _stills = new MediaComposition();
        _stills.Clips.Add(clip);
    }

    public async Task<BitmapSource?> StillAsync(TimeSpan position, CancellationToken cancellationToken, bool fullResolution = false)
    {
        if (_stills is null || _player is null) return null;
        var session = _player.PlaybackSession;
        if (session.NaturalVideoWidth == 0 || session.NaturalVideoHeight == 0) return null;
        // Bound memory before decoding a still from an unusually large video.
        if (fullResolution && (ulong)session.NaturalVideoWidth * session.NaturalVideoHeight > 40_000_000)
            throw new NotSupportedException("This frame is too large for the screenshot editor.");
        double scale = fullResolution ? 1 : Math.Min(1, 640.0 / Math.Max(session.NaturalVideoWidth, session.NaturalVideoHeight));
        int width = Math.Max(1, (int)Math.Round(session.NaturalVideoWidth * scale));
        int height = Math.Max(1, (int)Math.Round(session.NaturalVideoHeight * scale));
        TimeSpan max = _stills.Duration > TimeSpan.FromMilliseconds(1)
            ? _stills.Duration - TimeSpan.FromMilliseconds(1) : TimeSpan.Zero;
        if (position > max) position = max;
        using var thumbnail = await _stills.GetThumbnailAsync(position, width, height, VideoFramePrecision.NearestFrame)
            .AsTask(cancellationToken);
        using var stream = thumbnail.AsStreamForRead();
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        if (fullResolution && (bitmap.PixelWidth != width || bitmap.PixelHeight != height))
            throw new InvalidOperationException("Windows did not return the frame at its original size.");
        return bitmap;
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        const uint child = 0x40000000, visible = 0x10000000, clipSiblings = 0x04000000;
        _hwnd = CreateWindowEx(0, "static", null, child | visible | clipSiblings,
            0, 0, 1, 1, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            // The sprite follows the child HWND bounds supplied by WPF. All UI
            // remains in WPF around this video-only rendering region.
            EnsureQueue();
            _compositor = new Compositor();
            _target = CreateTarget(_compositor, _hwnd);
            _visual = _compositor.CreateSpriteVisual();
            _backdrop = _compositor.CreateSpriteVisual();
            _backdrop.Brush = _compositor.CreateColorBrush(new Windows.UI.Color { A = 255 });
            _backdrop.Children.InsertAtTop(_visual);
            _target.Root = _backdrop;
            _player = new MediaPlayer { AutoPlay = false, IsMuted = true };
            _surface = _player.GetSurface(_compositor);
            _brush = _compositor.CreateSurfaceBrush(_surface.CompositionSurface);
            _brush.Stretch = CompositionStretch.Uniform;
            _visual.Brush = _brush;
            _player.MediaOpened += PlayerOpened;
            _player.MediaEnded += PlayerEnded;
            _player.MediaFailed += PlayerFailed;
        }
        catch (Exception ex)
        {
            ReleasePlayback();
            Post(() => Failed?.Invoke(ex.Message));
        }
        return new HandleRef(this, _hwnd);
    }

    private void PlayerOpened(MediaPlayer sender, object args)
    {
        Post(() =>
        {
            if (_player is null) return;
            var session = sender.PlaybackSession;
            Opened?.Invoke(session.NaturalVideoWidth == 0 ? TimeSpan.Zero : session.NaturalDuration);
        });
    }

    private void PlayerEnded(MediaPlayer sender, object args) => Post(() => Ended?.Invoke());
    private void PlayerFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        // Snapshot the event data before leaving the WinRT callback.
        string message = args.ErrorMessage;
        Post(() => Failed?.Invoke(message));
    }
    private void Post(Action action)
    {
        if (Dispatcher.HasShutdownStarted) return;
        _ = Dispatcher.BeginInvoke(new Action(() => { if (!_destroyed) action(); }));
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        // HwndHost's rectangle is already in native pixels.
        var size = new Vector2((float)Math.Max(1, rcBoundingBox.Width), (float)Math.Max(1, rcBoundingBox.Height));
        if (_visual is { } visual) visual.Size = size;
        if (_backdrop is { } backdrop) backdrop.Size = size;
    }

    private void ReleasePlayback()
    {
        if (_player is { } player)
        {
            player.MediaOpened -= PlayerOpened;
            player.MediaEnded -= PlayerEnded;
            player.MediaFailed -= PlayerFailed;
            player.Dispose();
            _player = null;
        }
        _source?.Dispose(); _source = null;
        if (_target is not null) _target.Root = null;
        (_brush as IDisposable)?.Dispose(); _brush = null;
        (_surface as IDisposable)?.Dispose(); _surface = null;
        (_visual as IDisposable)?.Dispose(); _visual = null;
        (_backdrop as IDisposable)?.Dispose(); _backdrop = null;
        _stills = null;
        (_target as IDisposable)?.Dispose(); _target = null;
        _compositor?.Dispose(); _compositor = null;
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        _destroyed = true;
        try { ReleasePlayback(); }
        finally { DestroyWindow(hwnd.Handle); _hwnd = IntPtr.Zero; }
    }

    private static void EnsureQueue()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() is not null) return;
        var options = new QueueOptions { Size = Marshal.SizeOf<QueueOptions>(), ThreadType = 2, ApartmentType = 0 };
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out var queue));
        try { _ownedQueue = MarshalInspectable<Windows.System.DispatcherQueueController>.FromAbi(queue); }
        finally { Marshal.Release(queue); }
    }

    private static DesktopWindowTarget CreateTarget(Compositor compositor, IntPtr hwnd)
    {
        var guid = new Guid("29e691fa-4567-4dca-b319-d0f207eb6807"); // ICompositorDesktopInterop
        var inspectable = ((IWinRTObject)compositor).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(inspectable, in guid, out var interop));
        try
        {
            IntPtr method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(interop), 3 * IntPtr.Size);
            var create = Marshal.GetDelegateForFunctionPointer<CreateDesktopWindowTarget>(method);
            Marshal.ThrowExceptionForHR(create(interop, hwnd, 0, out var target));
            try { return MarshalInspectable<DesktopWindowTarget>.FromAbi(target); }
            finally { Marshal.Release(target); }
        }
        finally { Marshal.Release(interop); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueueOptions { public int Size, ThreadType, ApartmentType; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateDesktopWindowTarget(IntPtr self, IntPtr hwnd, int topmost, out IntPtr target);
    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(QueueOptions options, out IntPtr controller);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string? title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr extra);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr handle);
}
