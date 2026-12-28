using System.Diagnostics;
using System.Security.Cryptography;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Runtime.Versioning;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Snipit.Core;

namespace Snipit;

/// <summary>Which audio sources ride along with a recording (each is best-effort: a missing device just drops out).</summary>
internal sealed record AudioOptions(bool System, bool Mic);

/// <summary>Everything the Recorder window asks the host to start — one object so the surface and the host stay in step.</summary>
internal sealed record RecordRequest(MonitorInfo Monitor, bool UseRegion, int Fps, bool SystemAudio, bool Mic, string Quality, int MaxMinutes, int MaxMb, bool Gif, string SizeName, RectPx? RegionRect = null, bool SoftwareEncoding = false);

/// <summary>
/// Monitor recording to MP4 (H.264) on the WGC stream + MediaTranscoder
/// with hardware or software encoding requested explicitly. The transcoder pulls the
/// newest completed frame; a frame's duration is set when its successor
/// arrives, and Stop flushes the last one.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class ScreenRecorder : IRecording
{
    public string? Warning { get; private set; }
    private readonly WgcStream _stream;
    private readonly MediaStreamSource _source;
    private readonly RecordingOutput _video;
    private readonly CancellationTokenSource _transcodeCancel = new();
    private int _frames, _converted, _delivered;
    private readonly int _fps;
    private readonly object _gate = new();
    private MediaStreamSample? _ready, _pending;
    private RecordingFrameBuffers.Lease? _readyBuffer, _pendingBuffer;
    private TimeSpan _pendingTs;
    private MediaStreamSourceSampleRequest? _waiting;
    private MediaStreamSourceSampleRequestDeferral? _waitingDeferral;
    private TimeSpan? _base;
    private bool _stopping;
    private Task? _transcode;
    private readonly RectPx? _crop;
    private readonly TimeSpan _frameInterval;
    private TimeSpan? _lastPixelTs;
    private readonly PixelCanvas? _pixels;
    private readonly RecordingFrameBuffers? _pixelBuffers;
    private int _readingPixels, _poolDrops, _cpuProcessed, _cpuReadyDrops;
    private long _cpuLastDeliveredTicks = -1, _cpuMaxObservedDropGapTicks;
    private TimeSpan _mediaEnd, _tailDuration, _requestedDuration;
    private Exception? _cpuFeedFailure;
    private readonly string? _audioDir;
    private readonly List<WasapiCapture> _captures = new();
    private readonly PauseClock _clock = new();
    // Audio pause support: each pause closes the current segment files and a
    // resume opens the next pair; at Stop the segments join back into one track
    // per source, so paused time is absent from the audio exactly as from the video.
    private bool _wantSystem, _wantMic;
    private int _segment;
    private readonly List<string> _sysSegments = new(), _micSegments = new();
    private readonly HashSet<string> _unfinishedAudio = new(StringComparer.OrdinalIgnoreCase);
    private LimitWatcher? _watcher;

    /// <summary>Raised once when a time/size limit trips; the owner stops the recording through the normal path.</summary>
    public event Action? LimitReached;

    public string OutputPath { get; }

    /// <summary>Active recording time, including intervals where an unchanged desktop emits no new frame.</summary>
    public TimeSpan Elapsed
    {
        get
        {
            lock (_gate)
                return _stopping ? _mediaEnd :
                    _base is { } first ? CpuRecordingTiming.MediaEnd(_clock, first, SrtNow()) : TimeSpan.Zero;
        }
    }

    private ScreenRecorder(WgcStream stream, MediaStreamSource source, RecordingOutput video, int fps, RectPx? crop, string? audioDir)
    {
        _stream = stream; _source = source; _fps = fps; OutputPath = video.FinalPath; _video = video; _crop = crop; _audioDir = audioDir;
        _frameInterval = TimeSpan.FromSeconds(1.0 / fps);
        if (crop is { } area)
        {
            _pixelBuffers = new RecordingFrameBuffers(RecordingBgraLayout.Create(area.Width, area.Height).ByteCount);
            _pixels = new PixelCanvas();
        }
    }

    /// <summary>crop, when given, is a monitor-relative rectangle recorded through the pixel path.</summary>
    public static async Task<ScreenRecorder?> StartAsync(MonitorInfo monitor, string outputPath, int fps, RectPx? crop = null, AudioOptions? audio = null, string? qualityName = null, int maxSeconds = 0, long maxBytes = 0, string? sizeName = null, TimeSpan requestedDuration = default, bool softwareEncoding = false, CancellationToken startCancellation = default)
    {
        startCancellation.ThrowIfCancellationRequested();
        var stream = WgcStream.CreateMonitor(monitor);
        if (stream is null) return null;

        string? audioDir = null;
        var captures = new List<WasapiCapture>();
        ScreenRecorder? recorder = null;
        RecordingOutput? video = null;
        bool started = false;
        try
        {
            startCancellation.ThrowIfCancellationRequested();
            if (crop is { } c)
            {
                var area = RecordingBgraLayout.Create(stream.Size.Width, stream.Size.Height).ResolveCrop(c);
                var (ew, eh) = RecordingPlan.EvenSize(area.Width, area.Height);
                if (ew < 16 || eh < 16) throw new InvalidDataException("The recording area is too small.");
                crop = new RectPx(area.X, area.Y, ew, eh);
            }
            video = new RecordingOutput(outputPath, gif: false);
            // Audio tracks have their own scratch folder. The video always
            // stays beside its final destination until encoding is complete.
            bool sysOpened = false, micOpened = false;
            if (audio is { } want && (want.System || want.Mic))
            {
                audioDir = Directory.CreateTempSubdirectory("snipit-rec-").FullName;
                if (want.System && WasapiCapture.Start(loopback: true, Path.Combine(audioDir, "system-1.wav")) is { } sys) { captures.Add(sys); sysOpened = true; }
                if (want.Mic && WasapiCapture.Start(loopback: false, Path.Combine(audioDir, "mic-1.wav")) is { } mic) { captures.Add(mic); micOpened = true; }
                if (captures.Count == 0)
                {
                    Log.Warn("Recording audio was requested but no audio endpoint opened; recording video only.");
                    CleanAudioFiles(audioDir, Array.Empty<string>(), Array.Empty<string>());
                    audioDir = null;
                }
            }
            var (w, h) = crop is { } cp ? (cp.Width, cp.Height) : RecordingPlan.EvenSize(stream.Size.Width, stream.Size.Height);
            var (tw, th) = RecordingSize.Target(w, h, sizeName);
            // The stream descriptor declares the SOURCE size; the transcode profile
            // carries the TARGET size, so the transcoder scales either path (GPU
            // surfaces or composed pixel frames) down to the requested output size.
            // WGC surfaces and PixelCanvas buffers are raw BGRA8. Only the
            // output profile requests H.264; declaring compressed samples here
            // can cause the encoder to reject the raw frames.
            var props = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)w, (uint)h);
            // PixelCanvas delivers packed top-down BGRA bytes. Media Foundation
            // typically interprets unqualified system-memory RGB as bottom-up.
            // Declare the positive byte stride for the buffer path only; D3D11
            // surfaces already carry their own top-down layout.
            if (crop is not null)
                props.Properties[new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6")] = checked((uint)w * 4); // MF_MT_DEFAULT_STRIDE

            props.FrameRate.Numerator = (uint)RecordingPlan.ClampFps(fps); props.FrameRate.Denominator = 1;
            var outProps = VideoEncodingProperties.CreateH264();
            outProps.Width = (uint)tw; outProps.Height = (uint)th;
            outProps.FrameRate.Numerator = (uint)RecordingPlan.ClampFps(fps); outProps.FrameRate.Denominator = 1;
            outProps.Bitrate = RecordingPlan.Bitrate(tw, th, fps, RecordingQuality.Factor(qualityName));
            var descriptor = new VideoStreamDescriptor(props);
            var source = new MediaStreamSource(descriptor) { BufferTime = TimeSpan.Zero };
            recorder = new ScreenRecorder(stream, source, video, RecordingPlan.ClampFps(fps), crop, audioDir);
            recorder._requestedDuration = requestedDuration;
            recorder._captures.AddRange(captures);
            recorder._segment = 1;
            recorder._wantSystem = sysOpened;
            recorder._wantMic = micOpened;
            if (audio is { } requestedAudio)
                recorder.AddAudioWarning(RecordingAudioWarning.Missing(requestedAudio.System, requestedAudio.Mic, sysOpened, micOpened));
            if (recorder._wantSystem) recorder._sysSegments.Add(Path.Combine(audioDir!, "system-1.wav"));
            if (recorder._wantMic) recorder._micSegments.Add(Path.Combine(audioDir!, "mic-1.wav"));
            source.SampleRequested += recorder.OnSampleRequested;
            stream.FrameReady += recorder.OnFrame;
            startCancellation.ThrowIfCancellationRequested();
            stream.StartCapture(serializeCpuCallbacks: recorder._pixels is not null);
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Video = outProps;
            profile.Audio = null;
            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = !softwareEncoding };
            var destination = video.Stream.AsRandomAccessStream();
            PrepareTranscodeResult prep;
            try { prep = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, destination, profile).AsTask(startCancellation); }
            catch (System.Runtime.InteropServices.COMException ex) when (RecordingEncoder.SuggestSoftware(softwareEncoding, ex.HResult))
            {
                // Do not reopen any capture/device automatically. The failed attempt is cleaned by finally.
                throw new InvalidOperationException(RecordingEncoder.RecoveryMessage, ex);
            }
            startCancellation.ThrowIfCancellationRequested();
            if (!prep.CanTranscode) throw new InvalidOperationException("The recording encoder could not start: " + prep.FailureReason);
            recorder._transcode = prep.TranscodeAsync().AsTask(recorder._transcodeCancel.Token);
            if (maxSeconds > 0 || maxBytes > 0)
            {
                recorder._watcher = new LimitWatcher(maxSeconds, maxBytes, () => new FileInfo(video.ScratchPath).Length);
                recorder._watcher.Reached += () => recorder.LimitReached?.Invoke();
            }
            started = true;
            return recorder;
        }
        finally
        {
            if (!started)
            {
                if (recorder is not null) recorder.Dispose();
                else
                {
                    foreach (var capture in captures) capture.Dispose();
                    CleanAudioFiles(audioDir, Array.Empty<string>(), Array.Empty<string>());
                    stream.Dispose(); video?.Dispose();
                }
            }
        }
    }

    private void OnFrame(Direct3D11CaptureFrame frame)
    {
        MediaStreamSourceSampleRequest? deliver = null;
        MediaStreamSourceSampleRequestDeferral? deliverDeferral = null;
        MediaStreamSample? deliverSample = null;
        RecordingFrameBuffers.Lease? deliverBuffer = null;
        using (frame)
        {
            TimeSpan ts;
            lock (_gate)
            {
                if (_stopping || _clock.IsPaused) return;
                _base ??= frame.SystemRelativeTime;
                ts = _clock.MediaTime(frame.SystemRelativeTime - _base.Value);
            }
            var sample = MakeSample(frame, ts, out var sampleBuffer);
            if (sample is null) return; // throttled, stopping, or all CPU output buffers in use
            Interlocked.Increment(ref _converted);
            // The local lease is returned if sample preparation fails before
            // the queue takes it. After delivery only Processed returns it.
            try
            {
                lock (_gate)
                {
                    if (_stopping) return;
                    if (_pending is not null)
                    {
                        _pending.Duration = ts - _pendingTs;
                        if (_readyBuffer is { } replaced)
                        {
                            Interlocked.Increment(ref _cpuReadyDrops);
                            ObserveCpuDropGap(_ready!.Timestamp, Interlocked.Read(ref _cpuLastDeliveredTicks));
                            replaced.Dispose(); // never handed to the encoder
                        }
                        _ready = _pending; _readyBuffer = _pendingBuffer;
                        if (_waiting is not null)
                        {
                            deliver = _waiting; deliverDeferral = _waitingDeferral;
                            deliverSample = _ready; deliverBuffer = _readyBuffer;
                            _ready = null; _readyBuffer = null; _waiting = null; _waitingDeferral = null;
                        }
                    }
                    _pending = sample; _pendingBuffer = sampleBuffer; _pendingTs = ts; _frames++;
                    sampleBuffer = null;
                }
            }
            finally { sampleBuffer?.Dispose(); }
        }
        if (deliver is not null) DeliverSample(deliver, deliverDeferral, deliverSample, deliverBuffer);
    }

    /// <summary>Uncropped video keeps its GPU surface path. The CPU path leases one owned sample buffer.</summary>
    private MediaStreamSample? MakeSample(Direct3D11CaptureFrame frame, TimeSpan ts, out RecordingFrameBuffers.Lease? sampleBuffer)
    {
        sampleBuffer = null;
        if (_pixels is null) return MediaStreamSample.CreateFromDirect3D11Surface(frame.Surface, ts);
        if (Interlocked.Exchange(ref _readingPixels, 1) != 0) return null;
        RecordingFrameBuffers.Lease? mine = null;
        try
        {
            if (!RecordingPlan.AcceptPixelFrame(ts, _lastPixelTs, _frameInterval)) return null;
            mine = _pixelBuffers!.TryRent();
            if (mine is null)
            {
                Interlocked.Increment(ref _poolDrops);
                ObserveCpuDropGap(ts, _lastPixelTs?.Ticks ?? -1);
                return null;
            }
            byte[] pixels = mine.Pixels;
            var dst = _pixels.Compose(_stream, frame, _crop, out _, out _, pixels);
            if (dst is null) return null;
            if (!ReferenceEquals(dst, pixels)) throw new InvalidDataException("The recording area changed size.");
            var sample = MediaStreamSample.CreateFromBuffer(dst.AsBuffer(), ts);
            _lastPixelTs = ts;
            sampleBuffer = mine;
            mine = null;
            return sample;
        }
        finally
        {
            mine?.Dispose();
            Volatile.Write(ref _readingPixels, 0);
        }
    }

    private void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
    {
        lock (_gate)
        {
            var sample = TakeAvailableSample(out var buffer);
            if (sample is not null)
            {
                DeliverSample(args.Request, null, sample, buffer);
                return;
            }
            if (_stopping) { args.Request.Sample = null; return; }
            _waiting = args.Request;
            _waitingDeferral = args.Request.GetDeferral();
        }
    }

    // Caller holds _gate. The last sample remains separately owned until the
    // ready sample is consumed; a request must not see end-of-stream first.
    private MediaStreamSample? TakeAvailableSample(out RecordingFrameBuffers.Lease? buffer)
    {
        if (_ready is { } ready)
        {
            buffer = _readyBuffer;
            _ready = null; _readyBuffer = null;
            return ready;
        }
        if (_stopping && _pending is { } last)
        {
            buffer = _pendingBuffer;
            _pending = null; _pendingBuffer = null;
            return last;
        }
        buffer = null;
        return null;
    }

    private void ObserveCpuDropGap(TimeSpan droppedAt, long lastGoodTicks)
    {
        long gap = droppedAt.Ticks - Math.Max(0, lastGoodTicks);
        long old;
        do
        {
            old = Interlocked.Read(ref _cpuMaxObservedDropGapTicks);
            if (gap <= old) return;
        }
        while (Interlocked.CompareExchange(ref _cpuMaxObservedDropGapTicks, gap, old) != old);
    }

    private void DeliverSample(MediaStreamSourceSampleRequest request, MediaStreamSourceSampleRequestDeferral? deferral,
        MediaStreamSample? sample, RecordingFrameBuffers.Lease? buffer = null)
    {
        try
        {
            if (sample is not null && buffer is not null)
            {
                void OnProcessed(MediaStreamSample sender, object _)
                {
                    try { sender.Processed -= OnProcessed; }
                    finally
                    {
                        buffer.Dispose();
                        Interlocked.Increment(ref _cpuProcessed);
                    }
                }
                try { sample.Processed += OnProcessed; }
                catch
                {
                    buffer.Dispose(); // assigning the sample has not started
                    throw;
                }
            }
            // If native assignment throws, do not reuse the buffer. It may
            // have crossed the boundary; only Processed can prove release.
            request.Sample = sample;
            if (sample is not null)
            {
                Interlocked.Increment(ref _delivered);
                if (buffer is not null) Interlocked.Exchange(ref _cpuLastDeliveredTicks, sample.Timestamp.Ticks);
            }
        }
        catch (Exception ex)
        {
            if (_pixels is not null) Interlocked.CompareExchange(ref _cpuFeedFailure, ex, null);
            throw;
        }
        finally
        {
            try { deferral?.Complete(); }
            catch (Exception ex)
            {
                if (_pixels is not null) Interlocked.CompareExchange(ref _cpuFeedFailure, ex, null);
                throw;
            }
        }
    }

    /// <summary>Flushes the last frame, ends the stream and waits for the file to finish writing.</summary>
    public async Task StopAsync()
    {
        try { await FinishAsync().ConfigureAwait(false); }
        finally
        {
            Log.Info($"MP4 recording: WGC callbacks={_stream.FrameCallbacks}, WGC frames={_stream.FramesReceived}, samples formed={_converted}, accepted={_frames}, delivered to encoder={_delivered}, CPU processed={_cpuProcessed}, CPU buffer drops={_poolDrops}, CPU ready drops={_cpuReadyDrops}.");
            if (_pixels is not null)
                Log.Info($"MP4 CPU timing: last captured={_pendingTs.TotalMilliseconds:F0} ms, stop={_mediaEnd.TotalMilliseconds:F0} ms, final sample={_tailDuration.TotalMilliseconds:F0} ms, max observed drop gap={TimeSpan.FromTicks(_cpuMaxObservedDropGapTicks).TotalMilliseconds:F0} ms.");
        }
    }

    private async Task FinishAsync()
    {
        var stopTime = SrtNow();
        _watcher?.Dispose(); _watcher = null;
        _stream.FrameReady -= OnFrame;
        _pixels?.RequestStop();
        MediaStreamSourceSampleRequest? waiting;
        MediaStreamSourceSampleRequestDeferral? deferral;
        MediaStreamSample? flush = null;
        RecordingFrameBuffers.Lease? flushBuffer = null;
        lock (_gate)
        {
            _stopping = true;
            if (_pending is not null)
            {
                // WGC can emit only one frame for a motionless desktop. Keep
                // its actual last image for the full active time on both paths,
                // and allow a ready sample to drain before the pending tail.
                if (_base is { } first)
                {
                    _mediaEnd = CpuRecordingTiming.MediaEnd(_clock, first, stopTime);
                    _tailDuration = CpuRecordingTiming.FinalFrameDuration(_pendingTs, _mediaEnd, _frameInterval);
                    _pending.Duration = _tailDuration;
                }
                else
                    _pending.Duration = _frameInterval;
            }
            waiting = _waiting; deferral = _waitingDeferral; _waiting = null; _waitingDeferral = null;
            if (waiting is not null) flush = TakeAvailableSample(out flushBuffer);
        }
        if (waiting is not null) DeliverSample(waiting, deferral, flush, flushBuffer);
        if (_pixels is not null) await Task.Run(_stream.DrainCpuCallbacks).ConfigureAwait(false);
        try
        {
            await RecordingOutput.FinishEncodingAsync(_transcode!, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _transcodeCancel.Cancel();
            throw new TimeoutException("The recording encoder did not finish.");
        }
        if (_stream.FrameFailure is { } captureError)
            throw new InvalidOperationException("The recorder could not process a captured frame.", captureError);
        if (_cpuFeedFailure is { } feedError)
            throw new InvalidOperationException("The recording encoder did not accept a captured frame.", feedError);
        if (_delivered == 0) throw new InvalidDataException("No video frames reached the recording encoder.");
        if (_pixels is not null)
            CpuRecordingTiming.RequireCoverage(TimeSpan.FromTicks(Interlocked.Read(ref _cpuMaxObservedDropGapTicks)), _frameInterval);
        CpuRecordingTiming.RequireRequestedTime(_requestedDuration, _mediaEnd, _frameInterval);
        _video.RequireContent(_frames);
        await VerifyPlaybackAsync(_video.ScratchPath).ConfigureAwait(false);
        if (_audioDir is not null)
        {
            CloseAudioCaptures();
            using var mux = new RecordingOutput(OutputPath, gif: false, verifyCopy: true);
            try
            {
                await MuxWithAudioAsync(_video.ScratchPath, mux).ConfigureAwait(false);
                mux.RequireContent(_frames);
                await VerifyPlaybackAsync(mux.ScratchPath).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error("Audio mux failed; keeping the silent video", ex);
                _video.Publish(_frames);
                AddAudioWarning("Audio could not be added; the video was saved without sound.");
                return;
            }
            mux.Publish(_frames);
            return;
        }
        _video.Publish(_frames);
    }

    private async Task VerifyPlaybackAsync(string path)
    {
        // Check the staged MP4's actual video duration. Sample metadata alone
        // is insufficient when the encoder drops or shortens a real tail.
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(budget.Token).ConfigureAwait(false);
        var video = await file.Properties.GetVideoPropertiesAsync().AsTask(budget.Token).ConfigureAwait(false);
        Log.Info($"MP4 duration check: recorded={_mediaEnd.TotalMilliseconds:F0} ms, playback={video.Duration.TotalMilliseconds:F0} ms.");
        CpuRecordingTiming.RequirePlaybackTime(_mediaEnd, video.Duration, _frameInterval);
    }

    /// <summary>Renders video and audio only into this recording's private staging file.</summary>
    private async Task MuxWithAudioAsync(string videoPath, RecordingOutput mux)
    {
        string? audioPath = BuildAudioTrack();
        if (audioPath is null) throw new InvalidDataException("No requested audio samples were captured.");
        string ffmpeg = FfmpegLocator.FindBundled()
            ?? throw new InvalidOperationException("Bundled FFmpeg is unavailable for recording audio.");
        await RenderAudioMuxAsync(ffmpeg, videoPath, audioPath, mux, _mediaEnd).ConfigureAwait(false);
    }

    // The same file-only path is testable with synthetic video and WAV inputs,
    // without opening an audio endpoint or taking a screen capture.
    internal static async Task RenderAudioMuxAsync(string ffmpeg, string videoPath, string audioPath, RecordingOutput mux, TimeSpan videoDuration)
    {
        if (!mux.Stream.CanRead || !mux.Stream.CanWrite || mux.Stream.Length != 0)
            throw new InvalidDataException("Audio mux requires a still-held empty recording scratch stream.");
        using var scratch = new RecordingMuxScratch();
        scratch.RequireAbsent();
        var args = RecordingAudioMuxPlan.Arguments(videoPath, audioPath, scratch.OutputPath);
        using var budget = new CancellationTokenSource(RecordingAudioMuxPlan.Timeout(videoDuration));
        var (exit, tail) = await FfmpegExport.RunAsync(ffmpeg, args, budget.Token).ConfigureAwait(false);
        if (!RecordingAudioMuxPlan.Completed(exit, tail))
        {
            Log.Warn($"Recording audio mux failed ({exit}): {tail}");
            throw new InvalidOperationException("FFmpeg could not add the recorded audio.");
        }
        // The first-pass video is stream-copied, never encoded again. Still read
        // back the actual private output and require a usable embedded audio track.
        using var admission = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var input = await StorageFile.GetFileFromPathAsync(videoPath).AsTask(admission.Token).ConfigureAwait(false);
        using var verifiedOutput = scratch.OpenCompleted();
        var output = await StorageFile.GetFileFromPathAsync(scratch.OutputPath).AsTask(admission.Token).ConfigureAwait(false);
        var before = await input.Properties.GetVideoPropertiesAsync().AsTask(admission.Token).ConfigureAwait(false);
        var after = await output.Properties.GetVideoPropertiesAsync().AsTask(admission.Token).ConfigureAwait(false);
        if (before.Width == 0 || before.Height == 0 || after.Width != before.Width || after.Height != before.Height)
            throw new InvalidDataException("The audio mux did not preserve the video dimensions.");
        var muxed = await MediaClip.CreateFromFileAsync(output).AsTask(admission.Token).ConfigureAwait(false);
        if (!muxed.EmbeddedAudioTracks.Any(track => track.GetAudioEncodingProperties() is { ChannelCount: 2, SampleRate: 48000 } props
                && string.Equals(props.Subtype, MediaEncodingSubtypes.Aac, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The rendered video has no usable stereo AAC audio track.");
        // FFmpeg never opens the final-directory stage. Copy from the still-held
        // verified ordinary file to the exclusively created, still-held stream,
        // then compare hashes through those same handles before publication.
        using var copyBudget = new CancellationTokenSource(RecordingAudioMuxPlan.Timeout(videoDuration));
        byte[] expected = await SHA256.HashDataAsync(verifiedOutput, copyBudget.Token).ConfigureAwait(false);
        verifiedOutput.Position = 0;
        await verifiedOutput.CopyToAsync(mux.Stream, copyBudget.Token).ConfigureAwait(false);
        mux.Stream.Flush(flushToDisk: true);
        mux.Stream.Position = 0;
        byte[] actual = await SHA256.HashDataAsync(mux.Stream, copyBudget.Token).ConfigureAwait(false);
        if (mux.Stream.Length != verifiedOutput.Length || !expected.AsSpan().SequenceEqual(actual))
            throw new InvalidDataException("The audio mux staging copy did not match the verified output.");
    }

    private void AddAudioWarning(string? warning)
    {
        if (warning is null) return;
        if (Warning is null) Warning = warning;
        else if (!Warning.Contains(warning, StringComparison.Ordinal)) Warning += " " + warning;
    }

    private void CloseAudioCaptures()
    {
        foreach (var capture in _captures)
        {
            capture.Dispose();
            if (!capture.TrackReady) _unfinishedAudio.Add(capture.Path);
            if (capture.Failed || !capture.TrackReady)
                AddAudioWarning(capture.Loopback ? "System sound capture ended early; part of the track may be missing." :
                    "Microphone capture ended early; part of the track may be missing.");
        }
        _captures.Clear();
    }

    private string? BuildAudioTrack()
    {
        var tracks = new List<(string Path, int Rate)>();
        // Rates were captured on the WasapiCapture objects; after Dispose they are gone, so the WAV headers carry them.
        string? sysPath = JoinSegments(_sysSegments, "system.wav");
        string? micPath = JoinSegments(_micSegments, "mic.wav");
        AddAudioWarning(RecordingAudioWarning.Missing(_wantSystem, _wantMic, sysPath is not null, micPath is not null));
        if (sysPath is not null) tracks.Add((sysPath, ReadWavRate(sysPath)));
        if (micPath is not null) tracks.Add((micPath, ReadWavRate(micPath)));
        if (tracks.Count == 0) return null;
        if (tracks.Count == 1) return tracks[0].Path;
        string mixedPath = Path.Combine(_audioDir!, "mixed.wav");
        MixTracksStreaming(tracks[0], tracks[1], mixedPath);
        return mixedPath;
    }

    /// <summary>
    /// Mixes two captured tracks (system + mic) into one WAV without ever holding
    /// a whole track in memory: A is read in chunks, B is resampled on the fly
    /// (Core PcmResampler — sample-identical to the whole-array resample) and
    /// metered out against A's position, so the pairing matches PcmMix.Mix over
    /// the full tracks while memory stays bounded by the chunk size.
    /// </summary>
    private static void MixTracksStreaming((string Path, int Rate) a, (string Path, int Rate) b, string mixedPath)
    {
        const int ChunkFrames = 8192;
        using var aReader = new WavReader(File.OpenRead(a.Path));
        using var bReader = new WavReader(File.OpenRead(b.Path));
        using var outFs = new FileStream(mixedPath, FileMode.Create, FileAccess.Write);
        using var writer = new WavWriter(outFs, aReader.SampleRate, aReader.Channels);
        var resampler = new PcmResampler(bReader.Channels, bReader.SampleRate, aReader.SampleRate);
        var aBuf = new short[ChunkFrames * aReader.Channels];
        var bBuf = new short[ChunkFrames * bReader.Channels];
        var bPending = new List<short>();
        int bOff = 0;
        bool bDone = false, bFinished = false;

        void TopUpB(int wantSamples)
        {
            while (bPending.Count - bOff < wantSamples && !bDone)
            {
                int n = bReader.Read(bBuf);
                if (n == 0) { bDone = true; break; }
                bPending.AddRange(resampler.Process(bBuf.AsSpan(0, n)));
            }
            if (bDone && !bFinished)
            {
                bFinished = true;
                bPending.AddRange(resampler.Finish());
            }
            if (bOff > ChunkFrames * 2) { bPending.RemoveRange(0, bOff); bOff = 0; }
        }

        while (true)
        {
            int aRead = aReader.Read(aBuf);
            if (aRead == 0)
            {
                // A is over: whatever resampled B remains plays out on its own.
                TopUpB(int.MaxValue);
                int left = bPending.Count - bOff;
                if (left > 0) writer.Write(bPending.GetRange(bOff, left).ToArray());
                break;
            }
            TopUpB(aRead);
            int take = Math.Min(aRead, bPending.Count - bOff);
            var bSlice = take > 0 ? bPending.GetRange(bOff, take).ToArray() : Array.Empty<short>();
            bOff += take;
            writer.Write(PcmMix.Mix(aBuf.AsSpan(0, aRead), bSlice));
        }
    }

    /// <summary>One segment plays as-is; several join (streaming) into a single track file. Missing or header-only segments do not count.</summary>
    private string? JoinSegments(List<string> segments, string joinedName)
    {
        var real = segments.Where(p => !_unfinishedAudio.Contains(p) && File.Exists(p) && new FileInfo(p).Length > 44).ToList();
        if (real.Count == 0) return null;
        if (real.Count == 1) return real[0];
        string joined = Path.Combine(_audioDir!, joinedName);
        var streams = real.Select(p => (Stream)File.OpenRead(p)).ToList();
        try
        {
            using var outFs = new FileStream(joined, FileMode.Create, FileAccess.Write);
            WavConcat.Concatenate(streams, outFs);
        }
        finally { foreach (var s in streams) s.Dispose(); }
        return joined;
    }

    public bool IsPaused => _clock.IsPaused;

    /// <summary>
    /// Pauses or resumes the recording. While paused, frames are dropped and
    /// every later timestamp shifts by the paused span; the audio captures close
    /// their segment files and reopen fresh ones on resume, so the pause is cut
    /// from the audio exactly as from the video.
    /// </summary>
    public void SetPaused(bool paused)
    {
        lock (_gate)
        {
            if (_stopping || paused == _clock.IsPaused) return;
            var wall = SrtNow() - (_base ?? SrtNow());
            if (paused)
            {
                _clock.Pause(wall);
                CloseAudioCaptures();
            }
            else
            {
                _clock.Resume(wall);
                _segment++;
                if (_audioDir is not null)
                {
                    if (_wantSystem && WasapiCapture.Start(loopback: true, Path.Combine(_audioDir, $"system-{_segment}.wav")) is { } sys)
                    { _captures.Add(sys); _sysSegments.Add(sys.Path); }
                    else if (_wantSystem) AddAudioWarning("System sound could not resume; part of the recording may be missing sound.");
                    if (_wantMic && WasapiCapture.Start(loopback: false, Path.Combine(_audioDir, $"mic-{_segment}.wav")) is { } mic)
                    { _captures.Add(mic); _micSegments.Add(mic.Path); }
                    else if (_wantMic) AddAudioWarning("Microphone audio could not resume; part of the recording may be missing it.");
                }
            }
        }
    }

    /// <summary>Now, in the SystemRelativeTime (QPC) domain the frame timestamps use. Shared with the GIF recorder.</summary>
    internal static TimeSpan SrtNow() =>
        TimeSpan.FromTicks((long)(Stopwatch.GetTimestamp() * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency)));

    private static int ReadWavRate(string path)
    {
        using var fs = File.OpenRead(path);
        fs.Position = 24;
        var b = new byte[4]; _ = fs.Read(b, 0, 4);
        return BitConverter.ToInt32(b, 0);
    }

    private static void CleanAudioFiles(string? directory, IEnumerable<string> system, IEnumerable<string> mic)
    {
        if (directory is null) return;
        foreach (var path in system.Concat(mic).Concat(new[] { "system-1.wav", "mic-1.wav",
                 "system.wav", "mic.wav", "mixed.wav" }.Select(name => Path.Combine(directory, name))))
        {
            try { File.Delete(path); }
            catch (IOException ex) { Log.Debug("Ignored during recording cleanup: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { Log.Debug("Ignored during recording cleanup: " + ex.Message); }
        }
        try { Directory.Delete(directory, recursive: false); }
        catch (IOException ex) { Log.Debug("Ignored during recording cleanup: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { Log.Debug("Ignored during recording cleanup: " + ex.Message); }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        MediaStreamSourceSampleRequest? waiting;
        MediaStreamSourceSampleRequestDeferral? deferral;
        lock (_gate)
        {
            _stopping = true;
            waiting = _waiting; deferral = _waitingDeferral;
            _waiting = null; _waitingDeferral = null;
        }
        _source.SampleRequested -= OnSampleRequested;
        _stream.FrameReady -= OnFrame;
        if (_transcode is { IsCompleted: false }) _transcodeCancel.Cancel();
        // Release a waiting native request on the nonpublishing abort path.
        // Do not feed queued frames merely to finish an abandoned video.
        if (waiting is not null)
        {
            try { DeliverSample(waiting, deferral, null); }
            catch (Exception ex) { Log.Error("Releasing aborted recording request failed", ex); }
        }
        if (_pixels is { } pixels)
        {
            pixels.RequestStop();
            _stream.DrainCpuCallbacks();
            pixels.Dispose();
        }
        _stream.Dispose();
        lock (_gate)
        {
            _pendingBuffer?.Dispose(); _pendingBuffer = null;
            _readyBuffer?.Dispose(); _readyBuffer = null;
            _pixelBuffers?.Dispose();
        }
        foreach (var capture in _captures) capture.Dispose();
        _transcodeCancel.Dispose();
        _video.Dispose();
        CleanAudioFiles(_audioDir, _sysSegments, _micSegments);
    }

}
