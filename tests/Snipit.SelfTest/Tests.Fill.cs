using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    private static void TestFill()
    {
        Area("Exact contiguous fill");
        // The first island wraps around a blocking pixel; the second touches only diagonally.
        // The first row also has a different alpha value with the same RGB.
        byte[] input = Expand([
            0, 0, 2, 1,
            0, 1, 0, 0,
            0, 0, 1, 0,
        ]);
        byte[] original = (byte[])input.Clone();
        byte[]? result = ContiguousFill.Create(input, 4, 3, 0, 0, 9, 8, 7);
        byte[] replacement = [7, 8, 9, 255];
        Check(input.SequenceEqual(original), "fill never changes the input buffer");
        Check(result is not null, "fill produces a changed copy");
        if (result is not null)
        {
            int[] connected = [0, 1, 4, 8, 9];
            Check(Enumerable.Range(0, 12).All(i => result.AsSpan(i * 4, 4).SequenceEqual(
                    connected.Contains(i) ? replacement : original.AsSpan(i * 4, 4))),
                "fill stays within the exact four-neighbor component, respects alpha and keeps unrelated bytes");
        }

        Check(ContiguousFill.Create(input, 4, 3, 0, 0, 3, 2, 1) is null, "same opaque color does not make a copy");
        Check(ContiguousFill.Create(input, 4, 3, -1, 0, 3, 2, 1) is null
            && ContiguousFill.Create(input, 4, 3, 4, 0, 9, 8, 7) is null
            && ContiguousFill.Create(input, 4, 3, 0, 3, 9, 8, 7) is null, "out-of-frame seeds do not fill");
        Check(ContiguousFill.Create(input, int.MaxValue, int.MaxValue, 0, 0, 9, 8, 7) is null
            && ContiguousFill.Supports(3840, 2160) && !ContiguousFill.Supports(8000, 8000), "fill checks size before copying or indexing");
        bool shortBufferWasRejected = false;
        try { _ = ContiguousFill.Create(input.AsSpan(0, 4), 4, 3, 0, 0, 9, 8, 7); }
        catch (ArgumentException) { shortBufferWasRejected = true; }
        Check(shortBufferWasRejected, "fill refuses an invalid buffer");

        var rng = new Random(552);
        bool matchesReference = true;
        for (int test = 0; test < 500; test++)
        {
            int w = rng.Next(1, 12), h = rng.Next(1, 12);
            int seed = rng.Next(w * h);
            var colors = Enumerable.Range(0, w * h).Select(_ => (byte)rng.Next(3)).ToArray();
            byte[] source = Expand(colors);
            var actual = ContiguousFill.Create(source, w, h, seed % w, seed / w, 9, 8, 7);
            var expected = ReferenceFill(colors, source, replacement, w, h, seed);
            matchesReference &= actual is not null && actual.SequenceEqual(expected);
        }
        Check(matchesReference, "scanline fill matches a simple breadth-first reference on 500 seeded grids");

        static byte[] Expand(byte[] colors)
        {
            var bytes = new byte[colors.Length * 4];
            for (int i = 0; i < colors.Length; i++)
            {
                bytes[i * 4] = colors[i] == 1 ? (byte)8 : (byte)1;
                bytes[i * 4 + 1] = colors[i] == 1 ? (byte)9 : (byte)2;
                bytes[i * 4 + 2] = colors[i] == 1 ? (byte)10 : (byte)3;
                bytes[i * 4 + 3] = colors[i] == 2 ? (byte)128 : (byte)255;
            }
            return bytes;
        }

        static byte[] ReferenceFill(byte[] colors, byte[] source, byte[] replacement, int w, int h, int seed)
        {
            var output = (byte[])source.Clone();
            var seen = new bool[colors.Length];
            var queue = new Queue<int>();
            Visit(seed % w, seed / w);
            while (queue.TryDequeue(out int i))
            {
                int x = i % w, y = i / w;
                Visit(x - 1, y); Visit(x + 1, y); Visit(x, y - 1); Visit(x, y + 1);
            }
            return output;

            void Visit(int x, int y)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) return;
                int i = y * w + x;
                if (seen[i] || colors[i] != colors[seed]) return;
                seen[i] = true;
                replacement.CopyTo(output, i * 4);
                queue.Enqueue(i);
            }
        }
    }
}
