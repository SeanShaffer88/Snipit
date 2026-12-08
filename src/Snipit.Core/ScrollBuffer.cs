namespace Snipit.Core;

/// <summary>
/// Growable accumulation buffer for wheel-driven scrolling capture
/// (RESOURCE-REVIEW §3.2). Capacity is kept separate from the used rows: the
/// backing array doubles when it has to grow instead of being reallocated at
/// exactly the new size on every strip, so appending N strips copies the
/// accumulated image a logarithmic number of times rather than N times.
/// <see cref="Height"/> is always the used rows — callers clamp it (the wheel
/// path clamps to its MaxHeight) — never the array length.
/// </summary>
public sealed class ScrollBuffer
{
    private byte[] _buffer;

    public ScrollBuffer(int width, ReadOnlySpan<byte> firstStrip, int firstHeight)
    {
        if (width < 1) throw new ArgumentException("Width must be at least 1px.", nameof(width));
        if (firstHeight < 1) throw new ArgumentException("First strip must be at least 1px tall.", nameof(firstHeight));
        if (firstStrip.Length < (long)width * firstHeight * 4)
            throw new ArgumentException("First strip holds fewer pixels than width x height BGRA.", nameof(firstStrip));
        Width = width;
        _buffer = new byte[width * firstHeight * 4];
        firstStrip[.._buffer.Length].CopyTo(_buffer);
        Height = firstHeight;
    }

    public int Width { get; }

    /// <summary>Used rows. This — not the backing array length — is the image height.</summary>
    public int Height { get; private set; }

    /// <summary>Rows the backing array can currently hold (always &gt;= <see cref="Height"/>).</summary>
    public int CapacityRows => _buffer.Length / (Width * 4);

    /// <summary>The used pixels: exactly <see cref="Height"/> rows.</summary>
    public ReadOnlySpan<byte> UsedPixels => _buffer.AsSpan(0, Height * Width * 4);

    /// <summary>
    /// Appends <paramref name="takeRows"/> rows of <paramref name="strip"/> starting
    /// at row <paramref name="skipRows"/> (the measured overlap) to the bottom.
    /// </summary>
    public void Append(ReadOnlySpan<byte> strip, int skipRows, int takeRows)
    {
        int rowBytes = Width * 4;
        if (skipRows < 0) throw new ArgumentOutOfRangeException(nameof(skipRows));
        if (takeRows < 0) throw new ArgumentOutOfRangeException(nameof(takeRows));
        if (takeRows == 0) return;
        if (strip.Length < (long)(skipRows + takeRows) * rowBytes)
            throw new ArgumentException("Strip holds fewer rows than skip + take.", nameof(strip));
        EnsureCapacity(Height + takeRows);
        strip.Slice(skipRows * rowBytes, takeRows * rowBytes).CopyTo(_buffer.AsSpan(Height * rowBytes));
        Height += takeRows;
    }

    private void EnsureCapacity(int rows)
    {
        long need = (long)rows * Width * 4;
        if (_buffer.Length >= need) return;
        // Amortised growth: at least double, so repeated appends stay O(1) per row.
        var grown = new byte[Math.Max(need, _buffer.Length * 2L)];
        Array.Copy(_buffer, grown, Height * Width * 4);
        _buffer = grown;
    }

    /// <summary>An exact-size copy of the used pixels, for handing to an image constructor.</summary>
    public byte[] ToArray() => UsedPixels.ToArray();
}
