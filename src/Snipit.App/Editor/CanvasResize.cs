using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

/// <summary>Prepare resized base pixels and editable coordinates without changing the open project.</summary>
internal static class CanvasResize
{
    internal const int MaxSide = 16_384;
    internal const int MaxPixels = 16_000_000;

    internal static bool Supports(int width, int height) =>
        width is > 0 and <= MaxSide && height is > 0 and <= MaxSide && (long)width * height <= MaxPixels;

    internal static long ProportionalSide(int sourceSide, int sourceOther, int chosenSide) =>
        Math.Max(1, ((long)sourceOther * chosenSide + sourceSide / 2) / sourceSide);

    internal static BitmapSource RenderBase(BitmapSource image, int width, int height)
    {
        if (!Supports(width, height)) throw new ArgumentOutOfRangeException(nameof(width));
        var resized = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
            dc.DrawImage(image, new Rect(0, 0, width, height));
        resized.Render(visual);
        resized.Freeze();
        return resized;
    }

    internal static EditShape Relocate(EditShape shape, double scaleX, double scaleY)
    {
        double[]? points = null;
        if (shape.Points is { } original)
        {
            points = new double[original.Length];
            for (int i = 0; i < original.Length; i++)
                points[i] = original[i] * (i % 2 == 0 ? scaleX : scaleY);
        }

        // Keep the stroke and font settings. Stretching the text or baked decorations would
        // either distort the labels or require a second, incompatible vector layout model.
        return shape with
        {
            X1 = shape.X1 * scaleX,
            Y1 = shape.Y1 * scaleY,
            X2 = shape.X2 * scaleX,
            Y2 = shape.Y2 * scaleY,
            Points = points,
        };
    }
}
