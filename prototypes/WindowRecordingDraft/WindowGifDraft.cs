using Snipit.Core;

namespace Snipit.WindowRecordingDraft;

internal enum End { ManualStop, TargetClosed, TimeLimit, SizeLimit, Cancelled, WrongSource, InvalidFrame, OutputFailure }
internal enum Offer { Accepted, Ignored, Finished }
internal readonly record struct ClipResult(End Reason, string? SavedPath, int Frames)
{
    internal bool Saved => SavedPath is not null;
}

/// <summary>Test-only bounded GIF sink. The capture adapter must attach its per-item token to every frame.</summary>
internal sealed class WindowGifDraft : IDisposable
{
    internal static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(125);
    internal const int MaxFrames = 80;
    internal const int MaxBytes = 16 * 1024 * 1024;
    internal WindowIdentity Target { get; }
    internal object SourceToken { get; } = new();
    private readonly object _gate = new();
    private readonly IDisposable _lease;
    private readonly int _width, _height;
    private readonly string _destination, _partial;
    private readonly byte[] _palette;
    private byte[]? _pending;
    private TimeSpan _pendingAt;
    private FileStream? _file;
    private GifWriter? _gif;
    private int _written;
    private ClipResult? _result;

    internal WindowGifDraft(WindowIdentity target, int width, int height, string path, ReadOnlySpan<byte> palette, IDisposable lease)
    {
        if (palette.Length != 768) throw new ArgumentException("Expected a complete GIF palette.", nameof(palette));
        _destination = Path.GetFullPath(path);
        if (Path.GetExtension(_destination) is not string ext || !ext.Equals(".gif", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The window draft writes only GIF files.", nameof(path));
        Target = target;
        _width = width; _height = height; _palette = palette.ToArray(); _lease = lease;
        _partial = _destination + "." + Guid.NewGuid().ToString("N") + ".partial";
    }

    internal ClipResult? Result { get { lock (_gate) return _result; } }

    internal Offer Append(object source, int width, int height, ReadOnlySpan<byte> indices, TimeSpan time)
    {
        lock (_gate)
        {
            if (_result is not null) return Offer.Finished;
            if (!ReferenceEquals(source, SourceToken)) { Stop(End.WrongSource, time); return Offer.Finished; }
            if (width != _width || height != _height || indices.Length != _width * _height || time < TimeSpan.Zero)
            { Stop(End.InvalidFrame, time); return Offer.Finished; }
            if (time >= MaxDuration) { Stop(End.TimeLimit, MaxDuration); return Offer.Finished; }
            if (_pending is not null && time - _pendingAt < MinInterval) return Offer.Ignored;
            try
            {
                if (_pending is not null && !WritePending(time))
                { _pending = null; Stop(End.SizeLimit, time); return Offer.Finished; }
                _pending = indices.ToArray();
                _pendingAt = time;
                if (_written >= MaxFrames - 1)
                { Stop(End.TimeLimit, time + MinInterval); return Offer.Finished; }
                return Offer.Accepted;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Stop(End.OutputFailure, time);
                return Offer.Finished;
            }
        }
    }

    private bool WritePending(TimeSpan next)
    {
        if (_pending is null) return true;
        // Conservative upper bound: LZW emits at most two bytes per input pixel plus its block framing.
        // Reserve this and the trailer before each frame. Do not cut an encoded frame at the byte cap.
        long length = _file?.Position ?? 800L;
        if (length + 2L * _pending.Length + 8192 >= MaxBytes) return false;
        if (_gif is null)
        {
            _file = new FileStream(_partial, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            _gif = new GifWriter(_file, _width, _height, _palette);
        }
        double elapsed = (next - _pendingAt).TotalMilliseconds;
        ushort delay = (ushort)Math.Clamp((int)Math.Round(elapsed / 10), 2, (int)MaxDuration.TotalMilliseconds / 10);
        _gif.AddFrame(_pending, delay);
        _written++;
        return true;
    }

    internal ClipResult Stop(End reason, TimeSpan now)
    {
        lock (_gate)
        {
            if (_result is { } finished) return finished;
            bool keep = reason is End.ManualStop or End.TargetClosed or End.TimeLimit or End.SizeLimit;
            string? saved = null;
            try
            {
                try
                {
                    if (keep && !WritePending(now < TimeSpan.Zero ? TimeSpan.Zero : now < MaxDuration ? now : MaxDuration)) reason = End.SizeLimit;
                    if (keep && _written > 0)
                    {
                        _gif?.Dispose(); // writes the trailer, even for a one-frame clip
                        _file!.Flush(flushToDisk: true);
                    }
                }
                finally { _file?.Dispose(); }
                if (keep && _written > 0)
                {
                    File.Move(_partial, _destination, overwrite: false);
                    saved = _destination;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { reason = End.OutputFailure; }
            finally
            {
                try
                {
                    if (_file is not null && saved is null) File.Delete(_partial);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { reason = End.OutputFailure; }
                _pending = null;
                _result = new ClipResult(reason, saved, saved is null ? 0 : _written);
                _lease.Dispose();
            }
            return _result.Value;
        }
    }

    public void Dispose() => Stop(End.Cancelled, TimeSpan.Zero);
}
