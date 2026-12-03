using System.IO;

namespace Snipit.Core;

/// <summary>
/// Hand-written TARGA writer (type 2, uncompressed, 32-bit BGRA with alpha), so captures
/// can be saved as .tga without any package. Rows are written top-down (descriptor bit 5)
/// and the pixel order is already TGA's byte order, so no conversion is needed.
/// Output is deterministic.
/// </summary>
public static class TgaWriter
{
    public static void Write(Stream output, ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width is < 1 or > 65535) throw new ArgumentException("TGA image width must be 1..65535.", nameof(width));
        if (height is < 1 or > 65535) throw new ArgumentException("TGA image height must be 1..65535.", nameof(height));
        if (bgra.Length != (long)width * height * 4)
            throw new ArgumentException($"Expected {width}x{height}x4 = {(long)width * height * 4} BGRA bytes, got {bgra.Length}.", nameof(bgra));

        var header = new byte[18];
        header[2] = 2;
        header[12] = (byte)(width & 0xFF); header[13] = (byte)((width >> 8) & 0xFF);
        header[14] = (byte)(height & 0xFF); header[15] = (byte)((height >> 8) & 0xFF);
        header[16] = 32;
        header[17] = 0x28;
        output.Write(header);
        int row = width * 4;
        for (int y = 0; y < height; y++)
            output.Write(bgra.Slice(y * row, row));
    }
}
