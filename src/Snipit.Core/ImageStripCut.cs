namespace Snipit.Core;

public enum StripAxis { Rows, Columns }

/// <summary>Remove an inclusive range of pixel rows or columns without changing any retained pixel.</summary>
public static class ImageStripCut
{
    public const int MaxPixels = 16_000_000;

    public static bool Supports(int width, int height) =>
        width > 0 && height > 0 && (long)width * height <= MaxPixels;

    public static bool TryGetOutput(int width, int height, StripAxis axis, int first, int last,
        out int newWidth, out int newHeight)
    {
        newWidth = newHeight = 0;
        if (!Supports(width, height) || axis is not (StripAxis.Rows or StripAxis.Columns)) return false;
        int total = axis == StripAxis.Rows ? height : width;
        if (first < 1 || last < first || last > total) return false;
        int count = last - first + 1;
        if (count >= total) return false;
        newWidth = width - (axis == StripAxis.Columns ? count : 0);
        newHeight = height - (axis == StripAxis.Rows ? count : 0);
        return true;
    }

    /// <summary>Copy tightly packed BGRA into the smaller result. The source is not modified.</summary>
    public static byte[] Remove(ReadOnlySpan<byte> source, int width, int height, StripAxis axis, int first, int last)
    {
        if (!TryGetOutput(width, height, axis, first, last, out int newWidth, out int newHeight))
            throw new ArgumentException("A cut must remove part of one dimension of a supported image.");
        if (source.Length != width * height * 4)
            throw new ArgumentException("The buffer does not match the image dimensions.", nameof(source));

        int oldStride = width * 4;
        int newStride = newWidth * 4;
        int start = first - 1;
        byte[] output = new byte[newStride * newHeight];
        if (axis == StripAxis.Rows)
        {
            source[..(start * oldStride)].CopyTo(output);
            source[(last * oldStride)..].CopyTo(output.AsSpan(start * newStride));
            return output;
        }

        int beforeBytes = start * 4;
        int afterOffset = last * 4;
        for (int y = 0; y < height; y++)
        {
            var sourceRow = source.Slice(y * oldStride, oldStride);
            var outputRow = output.AsSpan(y * newStride, newStride);
            sourceRow[..beforeBytes].CopyTo(outputRow);
            sourceRow[afterOffset..].CopyTo(outputRow[beforeBytes..]);
        }
        return output;
    }
}
