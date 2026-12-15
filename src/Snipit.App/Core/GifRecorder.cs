using System.IO;
using System.Runtime.Versioning;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Capture;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// Recording straight to an animated GIF: WGC frames ride the pixel path,
/// are quantised by WPF to the halftone palette and streamed through the
/// Core GifWriter with real per-frame delays. Silent by nature, capped at
/// RecordingPlan.MaxGifFps. The file appears under its final name only at
/// Stop — until then it is a uniquely named staging file, so a killed run leaves no truncated GIF.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class GifRecorder : IRecording
{
    private readonly WgcStream _stream;
    private readonly RectPx? _crop;
    private readonly WebcamCapture? _webcam;
    private readonly WebcamOptions? _webcamOpts;
    private readonly TimeSpan _interval;
    private readonly string _sizeName;
    private (int W, int H)? _target;
    private readonly object _gate = new();
    private readonly PixelCanvas _pixels = new();
    private GifWriter? _writer;
    // Reused frame canvas (§3.4): AddIndexed copies the pixels out synchronously
    // inside OnFrame's lock, so the same buffer can serve every frame.
    private byte[]? _canvas;
    private readonly RecordingOutput _output;
    private LimitWatcher? _watcher;
    private WindowGifBudget? _budget;
    private long _windowBytes;
    private System.Threading.Timer? _windowTimer;
    private string? _limitReason;

    private void EndClip(string reason)
    {
        if (Interlocked.CompareExchange(ref _limitReason, reason, null) is null) LimitReached?.Invoke();
    }
    private readonly PauseClock _clock = new();
    private TimeSpan? _base;
    private TimeSpan _lastTs;
    private int _composed, _frames;
    private bool _stopping;

    public string? WindowStopReason => Volatile.Read(ref _limitReason) ?? _stream.StopReason;
    private void OnWindowEnded() => LimitReached?.Invoke();

    public string OutputPath { get; }
    public TimeSpan Elapsed => _lastTs;
    public event Action? LimitReached;

    public bool IsPaused => _clock.IsPaused;

    /// <summary>While paused, frames are dropped and later frame delays shift by the paused span, so the pause never appears in the GIF.</summary>
    public void SetPaused(bool paused)
    {
        lock (_gate)
        {
            if (_stopping || paused == _clock.IsPaused) return;
            var wall = ScreenRecorder.SrtNow() - (_base ?? ScreenRecorder.SrtNow());
            if (paused) _clock.Pause(wall); else _clock.Resume(wall);
        }
    }

    private GifRecorder(WgcStream stream, RecordingOutput output, int fps, RectPx? crop, WebcamCapture? webcam, WebcamOptions? webcamOpts, string sizeName)
    {
        _stream = stream; _output = output; OutputPath = output.FinalPath; _crop = crop; _webcam = webcam; _webcamOpts = webcamOpts; _sizeName = sizeName;
        _interval = TimeSpan.FromSeconds(1.0 / fps);
    }

    public static async Task<GifRecorder?> StartAsync(MonitorInfo monitor, string outputPath, int fps, RectPx? crop = null,
        WebcamOptions? webcam = null, int maxSeconds = 0, long maxBytes = 0, string? sizeName = null, Action<RecordingOutput>? trackPendingOutput = null, WindowRecorderIdentity? target = null)
    {
        var stream = target is { } chosen ? WgcStream.CreateWindow(chosen) : WgcStream.CreateMonitor(monitor);
        if (stream is null) return null;
        WebcamCapture? cam = null;
        RecordingOutput? output = null;
        GifRecorder? rec = null;
        bool started = false;
        try
        {
            RecordingBgraLayout.Create(stream.Size.Width, stream.Size.Height).ResolveCrop(crop);
            output = new RecordingOutput(outputPath, gif: true, allowPendingDelete: trackPendingOutput is not null);
            trackPendingOutput?.Invoke(output);
            if (webcam is { Enabled: true })
            {
                cam = await WebcamCapture.StartAsync();
                if (cam is null) Log.Warn("Webcam overlay was requested but no camera opened; recording without it.");
            }
            rec = new GifRecorder(stream, output, Math.Min(RecordingPlan.ClampFps(fps), RecordingPlan.MaxGifFps),
                crop, cam, webcam, RecordingSize.Sanitize(sizeName));
            if (target.HasValue)
            {
                rec._budget = new WindowGifBudget();
                rec._windowBytes = maxBytes > 0 ? Math.Min(WindowGifBudget.MaxBytes, maxBytes) : WindowGifBudget.MaxBytes;
                rec._windowTimer = new System.Threading.Timer(_ => rec.EndClip("The window GIF reached its time limit."),
                    null, TimeSpan.FromSeconds(WindowGifBudget.MaxSeconds), Timeout.InfiniteTimeSpan);
            }
            stream.WindowEnded += rec.OnWindowEnded;
            stream.FrameReady += rec.OnFrame;
            stream.StartCapture(serializeCpuCallbacks: true);
            if (!target.HasValue && (maxSeconds > 0 || maxBytes > 0))
            {
                rec._watcher = new LimitWatcher(maxSeconds, maxBytes, () => new FileInfo(output.ScratchPath).Length);
                rec._watcher.Reached += () => rec.LimitReached?.Invoke();
            }
            started = true;
            return rec;
        }
        finally
        {
            if (!started)
            {
                if (rec is not null) rec.Dispose();
                else { cam?.Dispose(); stream.Dispose(); output?.Dispose(); }
            }
        }
    }

    private void OnFrame(Direct3D11CaptureFrame frame)
    {
        using (frame)
        {
            lock (_gate)
            {
                if (_stopping || WindowStopReason is not null || _clock.IsPaused) return;
                _base ??= frame.SystemRelativeTime;
                var ts = _clock.MediaTime(frame.SystemRelativeTime - _base.Value);
                if (_budget is not null)
                {
                    if (!_budget.CanAccept(ts)) return;
                }
                else if (_writer is not null && ts - _lastTs < _interval * 0.9) return;
                var canvas = _pixels.Compose(_stream, frame, _crop, _webcam, _webcamOpts, out int w, out int h, _canvas);
                if (canvas is null) return;
                _composed++;
                _canvas = canvas;
                _target ??= RecordingSize.Target(w, h, _sizeName);
                if (_target.Value.W != w || _target.Value.H != h)
                {
                    var scaled = new byte[_target.Value.W * _target.Value.H * 4];
                    PixelBlit.ScaleCopy(canvas, w * 4, w, h, scaled, _target.Value.W * 4, 0, 0, _target.Value.W, _target.Value.H);
                    canvas = scaled; w = _target.Value.W; h = _target.Value.H;
                }
                if (_writer is null)
                {
                    _writer = new GifWriter(_output.Stream, w, h, AnimatedGifSink.PaletteRgb(), loopCount: 0);
                    _lastTs = ts;
                    AddIndexed(canvas, w, h, (ushort)Math.Clamp((int)Math.Round(_interval.TotalSeconds * 100), 2, 600));
                }
                else
                {
                    if (w != _writer.Width || h != _writer.Height) return; // display changed mid-record: skip the frame
                    ushort delay = (ushort)Math.Clamp((int)Math.Round((ts - _lastTs).TotalSeconds * 100), 2, 600);
                    _lastTs = ts;
                    AddIndexed(canvas, w, h, delay);
                }
            }
        }
    }

    private void AddIndexed(byte[] bgra, int w, int h, ushort delayCs)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
        var indexed = new FormatConvertedBitmap(bmp, PixelFormats.Indexed8, BitmapPalettes.Halftone256, 0);
        var indices = new byte[w * h];
        indexed.CopyPixels(indices, w, 0);
        if (_budget is null) _writer!.AddFrame(indices, delayCs);
        else
        {
            if (!_writer!.TryAddFrame(indices, _budget.Admit(_lastTs), _windowBytes))
            {
                EndClip("The window GIF reached its file size limit.");
                return;
            }
            if (_budget.Full) EndClip("The window GIF reached its playback duration limit.");
        }
        _frames++;
    }

    public async Task StopAsync()
    {
        _windowTimer?.Dispose();
        _stream.FrameReady -= OnFrame;
        _pixels.RequestStop();
        await Task.Run(_stream.DrainCpuCallbacks).ConfigureAwait(false);
        lock (_gate)
        {
            _stopping = true;
            _watcher?.Dispose(); _watcher = null;
            Log.Info($"GIF recording: WGC callbacks={_stream.FrameCallbacks}, WGC frames={_stream.FramesReceived}, frames composed={_composed}, frames written={_frames}.");
            _writer?.Dispose(); _writer = null;
            if (_stream.FrameFailure is { } captureError)
                throw new InvalidOperationException("The recorder could not process a captured frame.", captureError);
            _output.Publish(_frames);
        }
    }

    public void Dispose()
    {
        _windowTimer?.Dispose();
        _stream.FrameReady -= OnFrame;
        _watcher?.Dispose();
        _pixels.RequestStop();
        _stream.DrainCpuCallbacks();
        _pixels.Dispose();
        _stream.Dispose();
        _webcam?.Dispose();
        lock (_gate) { try { _writer?.Dispose(); } finally { _output.Dispose(); } }
    }
}
