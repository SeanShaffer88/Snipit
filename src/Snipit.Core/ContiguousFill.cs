using System.Runtime.InteropServices;

namespace Snipit.Core;

/// <summary>Exact four-neighbour flood fill on the unpremultiplied BGRA base image.</summary>
public static class ContiguousFill
{
    public const int MaximumPixels = 16 * 1024 * 1024;

    public static bool Supports(int width, int height) =>
        width > 0 && height > 0 && (long)width * height <= MaximumPixels;

    /// <summary>
    /// Returns a filled copy, or null for an unsupported size, outside seed, or unchanged color.
    /// All channels, including alpha, must match the seed. The replacement is always opaque.
    /// </summary>
    public static byte[]? Create(ReadOnlySpan<byte> source, int width, int height,
        int x, int y, byte red, byte green, byte blue)
    {
        if (!Supports(width, height) || (uint)x >= (uint)width || (uint)y >= (uint)height) return null;
        if (source.Length != width * height * 4)
            throw new ArgumentException("The buffer must have four bytes per pixel.", nameof(source));

        int seed = y * width + x;
        uint target = MemoryMarshal.Cast<byte, uint>(source)[seed];
        // Read the same byte order as the input cast; no dependence on native endianness.
        uint replacement = MemoryMarshal.Read<uint>(stackalloc byte[] { blue, green, red, 255 });
        if (target == replacement) return null;

        byte[] output = source.ToArray();
        var pixels = MemoryMarshal.Cast<byte, uint>(output);
        // Mark a whole horizontal run on discovery. The new color is the visited mark.
        // Each run is queued once; each filled pixel is scanned at most once for each
        // neighboring row. No recursion and no separate full-frame visited map.
        var pending = new Stack<(int Start, int End)>();
        FillRun(pixels, width, seed, target, replacement, pending);
        while (pending.TryPop(out var run))
        {
            if (run.Start >= width)
                VisitRow(pixels, width, run.Start - width, run.End - width, target, replacement, pending);
            if (run.End < pixels.Length - width)
                VisitRow(pixels, width, run.Start + width, run.End + width, target, replacement, pending);
        }
        return output;
    }

    private static void VisitRow(Span<uint> pixels, int width, int start, int end, uint target,
        uint replacement, Stack<(int Start, int End)> pending)
    {
        for (int i = start; i <= end; i++)
            if (pixels[i] == target)
                i = FillRun(pixels, width, i, target, replacement, pending);
    }

    private static int FillRun(Span<uint> pixels, int width, int seed, uint target,
        uint replacement, Stack<(int Start, int End)> pending)
    {
        int rowStart = seed / width * width, rowEnd = rowStart + width - 1;
        int start = seed, end = seed;
        while (start > rowStart && pixels[start - 1] == target) start--;
        while (end < rowEnd && pixels[end + 1] == target) end++;
        pixels.Slice(start, end - start + 1).Fill(replacement);
        pending.Push((start, end));
        return end;
    }
}
