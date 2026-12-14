using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    private static void TestWatermarkBlend()
    {
        Area("Watermark blending");
        byte[] source = [55, 66, 77, 0, 91, 53, 4, 128, 0, 0, 0, 255, 14, 15, 16, 0];
        byte[] previous = (byte[])source.Clone();
        byte[] coverage = [0, 0, 0, 255, 99, 99, 99, 128, 0, 0, 0, 255, 255, 255, 255, 0];
        var result = WatermarkBlend.Create(source, coverage, 200, 40, 20, 40);
        byte[] expected = [20, 40, 200, 102, 67, 49, 69, 153, 8, 16, 80, 255, 14, 15, 16, 0];
        Check(result is not null && result.SequenceEqual(expected), "watermark source-over matches exact colored alpha fixtures");
        Check(source.SequenceEqual(previous), "watermark blend does not mutate the source");
        Check(WatermarkBlend.Create(source, new byte[source.Length], 255, 255, 255, 40) is null
            && WatermarkBlend.Create(new byte[] { 0, 0, 0, 255 }, new byte[] { 1, 2, 3, 255 }, 0, 0, 0, 90) is null
            && WatermarkBlend.Create(source, coverage, 255, 0, 0, 0) is null, "empty coverage or unchanged output adds no effect");
        Check(WatermarkBlend.Supports(3840, 2160) && WatermarkBlend.Supports(16, 16)
            && !WatermarkBlend.Supports(15, 200) && !WatermarkBlend.Supports(8000, 8000)
            && !WatermarkBlend.Supports(int.MaxValue, int.MaxValue), "watermark caps source dimensions and total pixels");
        bool rejectedMask = false;
        try { _ = WatermarkBlend.Create(source, coverage.AsSpan(0, 3), 200, 40, 20, 40); }
        catch (ArgumentException) { rejectedMask = true; }
        Check(rejectedMask, "watermark rejects the wrong mask length");
    }
}
