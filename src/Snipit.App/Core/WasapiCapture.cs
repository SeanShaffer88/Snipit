using System.Runtime.InteropServices;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// WASAPI shared-mode capture of one default endpoint — the render endpoint
/// with the loopback flag for system sound, or the capture endpoint for the
/// microphone — written straight to a WAV file (stereo 16-bit at the device's
/// mix rate) on a background thread. The stream runs in WASAPI event-driven
/// mode: the capture thread waits on the buffer-ready event instead of
/// polling, and capture failures are logged (the file keeps whatever was
/// written). Classic COM interop only. Start returns null when the endpoint
/// does not exist or cannot be opened, and the caller simply records without
/// that source.
/// </summary>
internal sealed class WasapiCapture : IDisposable
{
    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly WavWriter _writer;
    private readonly FileStream _file;
    private readonly int _channels, _bits, _formatTag;
    private readonly Thread _thread;
    private readonly EventWaitHandle _bufferReady;
    private readonly ManualResetEvent _stopSignal = new(false);
    private volatile bool _stop, _failed, _trackReady, _abandoned;
    private readonly RecordingAudioCloseGate _closeGate = new();
    private bool _disposed;

    public int SampleRate { get; }
    public string Path { get; }
    public bool Loopback { get; }
    public bool Failed => _failed;
    public bool TrackReady => _trackReady;

    private WasapiCapture(IAudioClient client, IAudioCaptureClient capture, WavWriter writer, FileStream file,
        EventWaitHandle bufferReady, int sampleRate, int channels, int bits, int formatTag, string path, bool loopback)
    {
        _client = client; _capture = capture; _writer = writer; _file = file; _bufferReady = bufferReady;
        SampleRate = sampleRate; _channels = channels; _bits = bits; _formatTag = formatTag; Path = path; Loopback = loopback;
        _thread = new Thread(Run) { IsBackground = true, Name = "Snipit audio capture" };
    }

    public static WasapiCapture? Start(bool loopback, string wavPath)
    {
        FileStream? file = null;
        EventWaitHandle? bufferReady = null;
        WavWriter? writer = null;
        IAudioClient? openedClient = null;
        bool clientStarted = false, handedOff = false;
        string stage = "default endpoint";
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            CheckHr(enumerator.GetDefaultAudioEndpoint(loopback ? 0 : 1, 0, out var device));
            if (device is null) throw new InvalidOperationException("No default audio endpoint.");
            stage = "activate audio client";
            var clientIid = typeof(IAudioClient).GUID;
            CheckHr(device.Activate(ref clientIid, CLSCTX_ALL, IntPtr.Zero, out object clientObj));
            if (clientObj is not IAudioClient client) throw new InvalidOperationException("Audio client interface unavailable.");
            openedClient = client;
            stage = "read mix format";
            CheckHr(client.GetMixFormat(out IntPtr fmtPtr));
            if (fmtPtr == IntPtr.Zero) throw new InvalidDataException("Audio mix format unavailable.");
            WasapiMixFormat fmt;
            try
            {
                // GetMixFormat owns a native WAVEFORMATEXTENSIBLE descriptor until
                // CoTaskMemFree. Read only the packed header first, then the bounded
                // declared extension. Do not marshal a naturally aligned CLR struct.
                var header = new byte[WasapiMixFormat.HeaderSize];
                Marshal.Copy(fmtPtr, header, 0, header.Length);
                if (!WasapiMixFormat.TryGetDescriptorSize(header, out int size))
                    throw new InvalidDataException("Unsupported audio mix format header.");
                var descriptor = size == header.Length ? header : new byte[size];
                if (size != header.Length) Marshal.Copy(fmtPtr, descriptor, 0, descriptor.Length);
                if (!WasapiMixFormat.TryParse(descriptor, out fmt))
                    throw new InvalidDataException("Unsupported or invalid audio mix format.");
                stage = "initialize shared audio stream";
                uint flags = (loopback ? AUDCLNT_STREAMFLAGS_LOOPBACK : 0) | AUDCLNT_STREAMFLAGS_EVENTCALLBACK;
                CheckHr(client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 10_000_000, 0, fmtPtr, IntPtr.Zero));
            }
            finally { Marshal.FreeCoTaskMem(fmtPtr); }
            stage = "get audio capture service";
            var captureIid = typeof(IAudioCaptureClient).GUID;
            CheckHr(client.GetService(ref captureIid, out object captureObj));
            if (captureObj is not IAudioCaptureClient capture) throw new InvalidOperationException("Audio capture interface unavailable.");
            stage = "set audio buffer event";
            bufferReady = new EventWaitHandle(false, EventResetMode.AutoReset);
            CheckHr(client.SetEventHandle(bufferReady.SafeWaitHandle.DangerousGetHandle()));
            stage = "create audio track";
            file = new FileStream(wavPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            writer = new WavWriter(file, fmt.SampleRate, 2);
            stage = "start audio stream";
            CheckHr(client.Start());
            clientStarted = true;
            var cap = new WasapiCapture(client, capture, writer, file, bufferReady, fmt.SampleRate, fmt.Channels, fmt.Bits, fmt.Tag, wavPath, loopback);
            cap._thread.Start();
            handedOff = true; // only the successful capture owns the stream, event and track now
            return cap;
        }
        catch (Exception ex)
        {
            Log.Warn($"Audio capture could not start ({(loopback ? "system sound" : "microphone")}, {stage}, HRESULT 0x{unchecked((uint)ex.HResult):X8}); recording continues without it: {ex.Message}");
            return null;
        }
        finally
        {
            if (!handedOff)
            {
                // If a later startup step fails, stop only this owned stream before
                // releasing its event and scratch file. Never touch other endpoints.
                if (clientStarted)
                    try { openedClient!.Stop(); } catch (Exception ex) { Log.Debug("Audio startup cleanup: " + ex.Message); }
                try { writer?.Dispose(); } catch (Exception ex) { Log.Debug("Audio startup cleanup: " + ex.Message); }
                try { file?.Dispose(); } catch (Exception ex) { Log.Debug("Audio startup cleanup: " + ex.Message); }
                bufferReady?.Dispose();
                if (file is not null)
                    try { File.Delete(wavPath); } catch (IOException ex) { Log.Debug("Audio startup cleanup: " + ex.Message); }
                    catch (UnauthorizedAccessException ex) { Log.Debug("Audio startup cleanup: " + ex.Message); }
            }
        }
    }

    private static void CheckHr(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr, new IntPtr(-1));
    }

    private void Run()
    {
        var scratch = new short[48000 * 2]; // up to a second of stereo per packet batch; regrown if a packet is bigger
        var wait = new WaitHandle[] { _bufferReady, _stopSignal };
        try
        {
            while (!_stop)
            {
                if (_capture.GetNextPacketSize(out uint packet) < 0) { _failed = true; Log.Warn("Audio capture ended early: reading the packet size failed."); break; }
                if (packet == 0) { WaitHandle.WaitAny(wait); continue; }
                while (packet > 0 && !_stop)
                {
                    if (_capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _) < 0) { _failed = true; Log.Warn("Audio capture ended early: reading a packet failed."); return; }
                    try
                    {
                        int frameCount = checked((int)frames);
                        int needed = checked(frameCount * 2);
                        if (scratch.Length < needed) scratch = new short[needed];
                        bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                        if (!silent && data == IntPtr.Zero) throw new InvalidDataException("Audio packet data is unavailable.");
                        Convert(data, frameCount, silent, scratch);
                        _writer.Write(scratch.AsSpan(0, needed));
                    }
                    finally { CheckHr(_capture.ReleaseBuffer(frames)); }
                    if (_capture.GetNextPacketSize(out packet) < 0) { _failed = true; Log.Warn("Audio capture ended early: reading the packet size failed."); return; }
                }
            }
        }
        catch (Exception ex) { _failed = true; Log.Error("Audio capture thread failed; the file keeps whatever was written", ex); }
        finally { _closeGate.WorkerCompleted(CloseTrack); }
    }

    /// <summary>Converts one packet of the device mix format into stereo 16-bit PCM.</summary>
    private void Convert(IntPtr data, int frames, bool silent, short[] dst)
    {
        if (silent) { Array.Clear(dst, 0, frames * 2); return; }
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < 2; c++)
            {
                int srcChannel = _channels == 1 ? 0 : c;
                long offset = ((long)f * _channels + srcChannel);
                dst[f * 2 + c] = _formatTag switch
                {
                    WAVE_FORMAT_IEEE_FLOAT => PcmMix.FloatToPcm(BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data + (nint)(offset * 4)))),
                    _ when _bits == 32 => (short)(Marshal.ReadInt32(data + (nint)(offset * 4)) >> 16),
                    _ when _bits == 16 => Marshal.ReadInt16(data + (nint)(offset * 2)),
                    _ => 0,
                };
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop = true;
        _stopSignal.Set();
        bool finished = _thread.Join(TimeSpan.FromSeconds(2));
        try { CheckHr(_client.Stop()); }
        catch (Exception ex) { _failed = true; Log.Debug("Audio stream stop failed: " + ex.Message); }
        if (!finished && !_thread.Join(TimeSpan.FromSeconds(2)))
        {
            _failed = true;
            _abandoned = true;
            Log.Warn("Audio capture did not stop in time; the unfinished track will not be used.");
        }
        // Only the worker's completed state permits closing the writer/event. If
        // a native read is still stuck, leave its private resources owned until
        // Run finally completes. The caller will not mux the unfinalized WAV.
        _closeGate.RequestClose(CloseTrack);
    }

    private void CloseTrack()
    {
        bool finalized = true;
        try { _writer.Dispose(); }
        catch (Exception ex) { finalized = false; _failed = true; Log.Debug("Finalizing audio track failed: " + ex.Message); }
        try { _file.Dispose(); }
        catch (Exception ex) { finalized = false; _failed = true; Log.Debug("Closing audio track failed: " + ex.Message); }
        try { _bufferReady.Dispose(); _stopSignal.Dispose(); }
        catch (Exception ex) { _failed = true; Log.Debug("Closing audio signals failed: " + ex.Message); }
        _trackReady = finalized && !_abandoned;
        if (_abandoned)
            try { File.Delete(Path); } catch (IOException ex) { Log.Debug("Late audio cleanup: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { Log.Debug("Late audio cleanup: " + ex.Message); }
    }

    // ---- WASAPI COM ---------------------------------------------------------------

    private const int CLSCTX_ALL = 0x17;
    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
    private const int WAVE_FORMAT_IEEE_FLOAT = 3;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
