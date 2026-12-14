using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    private static void TestStripCut()
    {
        Area("Cut strips");
        const int width = 6, height = 5;
        byte[] source = Enumerable.Range(0, width * height * 4).Select(i => (byte)i).ToArray();
        byte[] before = (byte[])source.Clone();
        foreach (var (axis, first, last) in new[]
        {
            (StripAxis.Rows, 2, 3), (StripAxis.Rows, 1, 1), (StripAxis.Rows, height, height),
            (StripAxis.Columns, 2, 4), (StripAxis.Columns, 1, 1), (StripAxis.Columns, width, width),
        })
        {
            var removed = ImageStripCut.Remove(source, width, height, axis, first, last);
            byte[] expected = Enumerable.Range(0, width * height).Where(i =>
            {
                int side = (axis == StripAxis.Rows ? i / width : i % width) + 1;
                return side < first || side > last;
            }).SelectMany(i => before.Skip(i * 4).Take(4)).ToArray();
            Check(removed.SequenceEqual(expected), $"strip {axis}, {first}–{last}: all retained BGRA bytes match");
        }
        Check(source.SequenceEqual(before), "cut never modifies the source pixels");
        Check(ImageStripCut.TryGetOutput(1, 4, StripAxis.Rows, 1, 3, out int nw, out int nh) && nw == 1 && nh == 1,
            "a one-pixel-wide image can keep one row");
        Check(!ImageStripCut.TryGetOutput(6, 5, StripAxis.Rows, 1, 5, out _, out _)
            && !ImageStripCut.TryGetOutput(6, 5, StripAxis.Columns, 1, 6, out _, out _)
            && !ImageStripCut.TryGetOutput(6, 5, StripAxis.Rows, 0, 1, out _, out _)
            && !ImageStripCut.TryGetOutput(6, 5, StripAxis.Rows, 3, 2, out _, out _)
            && !ImageStripCut.TryGetOutput(6, 5, StripAxis.Rows, 4, 6, out _, out _)
            && !ImageStripCut.TryGetOutput(6, 5, (StripAxis)22, 1, 2, out _, out _)
            && !ImageStripCut.TryGetOutput(int.MaxValue, int.MaxValue, StripAxis.Rows, 1, 1, out _, out _),
            "invalid ranges, axes and image sizes cannot produce an empty or unbounded result");
        bool invalidBufferRejected = false;
        try { _ = ImageStripCut.Remove(source.AsSpan(0, source.Length - 1), width, height, StripAxis.Rows, 2, 2); }
        catch (ArgumentException) { invalidBufferRejected = true; }
        Check(invalidBufferRejected, "cut refuses a partial source buffer");
    }
}
