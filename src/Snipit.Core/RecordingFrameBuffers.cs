namespace Snipit.Core;

/// <summary>Checks recording dimensions before a surface can allocate managed buffers.</summary>
public readonly record struct RecordingBgraLayout(int Width, int Height, int Stride, int ByteCount)
{
    public const int MaxSourceBytes = 64 * 1024 * 1024;

    public static RecordingBgraLayout Create(int width, int height)
    {
        long stride = (long)width * 4;
        if (width <= 0 || height <= 0 || stride > MaxSourceBytes || height > MaxSourceBytes / stride)
            throw new InvalidDataException("The recording frame exceeds the supported CPU copy size.");
        return new(width, height, (int)stride, (int)(stride * height));
    }

    public void RequirePackedPlane(int width, int height, int offset, int stride)
    {
        if (width != Width || height != Height || offset != 0 || stride != Stride)
            throw new InvalidDataException("The recording frame has an unexpected BGRA row layout.");
    }

    public RectPx ResolveCrop(RectPx? crop)
    {
        var area = crop ?? new RectPx(0, 0, Width, Height);
        if (area.X < 0 || area.Y < 0 || area.Width <= 0 || area.Height <= 0
            || (long)area.X + area.Width > Width || (long)area.Y + area.Height > Height)
            throw new InvalidDataException("The recording area is outside the selected frame.");
        return area;
    }
}

/// <summary>Fixed-size backing buffers. A handed-off buffer must not be reused until the consumer returns its lease.</summary>
public sealed class RecordingFrameBuffers : IDisposable
{
    public const int MaxBufferedBytes = 160 * 1024 * 1024;
    // Small crops get enough room for normal encoder lookahead. At large
    // sizes the unchanged byte ceiling wins. Slots allocate only when rented.
    public const int MaxSlots = 32;
    private readonly object _gate = new();
    private readonly int _frameBytes;
    private readonly byte[]?[] _buffers;
    private readonly bool[] _used;
    private bool _closed;

    public int Capacity => _buffers.Length;

    public RecordingFrameBuffers(int frameBytes)
    {
        int count = frameBytes <= 0 ? 0 : Math.Min(MaxSlots, MaxBufferedBytes / frameBytes);
        if (count < 3) throw new InvalidDataException("The recording area exceeds the supported MP4 buffer size.");
        _frameBytes = frameBytes;
        _buffers = new byte[count][];
        _used = new bool[count];
    }

    public Lease? TryRent()
    {
        lock (_gate)
        {
            if (_closed) return null;
            for (int index = 0; index < _used.Length; index++)
            {
                if (_used[index]) continue;
                var pixels = _buffers[index] ??= new byte[_frameBytes];
                _used[index] = true;
                return new Lease(this, index, pixels);
            }
            return null;
        }
    }

    private void Release(int index)
    {
        lock (_gate)
        {
            _used[index] = false;
            if (_closed) _buffers[index] = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            for (int index = 0; index < _used.Length; index++)
                if (!_used[index]) _buffers[index] = null;
        }
    }

    public sealed class Lease : IDisposable
    {
        private RecordingFrameBuffers? _owner;
        private readonly int _index;
        private readonly byte[] _pixels;

        internal Lease(RecordingFrameBuffers owner, int index, byte[] pixels) =>
            (_owner, _index, _pixels) = (owner, index, pixels);

        public byte[] Pixels => Volatile.Read(ref _owner) is not null
            ? _pixels : throw new ObjectDisposedException(nameof(Lease));

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release(_index);
    }
}
