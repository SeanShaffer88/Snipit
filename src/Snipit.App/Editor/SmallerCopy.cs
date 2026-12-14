using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

/// <summary>A smaller, shareable PNG from the current picture, not a change to the editable master.</summary>
internal static class SmallerCopy
{
    // Keep the extra output render bounded, even when a large image is already open.
    private const int MaxOutputPixels = 16_000_000;
    private const int MaxSide = 16_384;

    internal static bool TryGetSize(string? text, int sourceWidth, int sourceHeight, out int width, out int height)
    {
        width = height = 0;
        if (sourceWidth < 1 || sourceHeight < 1
            || !int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int requestedWidth)
            || requestedWidth < 1 || requestedWidth >= sourceWidth || requestedWidth > MaxSide)
            return false;

        // Use the source ratio and round to the nearest pixel; very wide images need at least one row.
        long requestedHeight = Math.Max(1, ((long)requestedWidth * sourceHeight + sourceWidth / 2) / sourceWidth);
        if (requestedHeight > MaxSide || requestedWidth * requestedHeight > MaxOutputPixels) return false;
        width = requestedWidth;
        height = (int)requestedHeight;
        return true;
    }

    internal static BitmapSource Render(BitmapSource image, IReadOnlyList<EditShape> shapes, int width, int height)
    {
        if (!TryGetSize(width.ToString(CultureInfo.CurrentCulture), image.PixelWidth, image.PixelHeight,
                out _, out int expectedHeight) || height != expectedHeight)
            throw new ArgumentOutOfRangeException(nameof(width), "The copy must be smaller and keep the image proportions.");

        var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(image, new Rect(0, 0, width, height));
            dc.PushTransform(new ScaleTransform((double)width / image.PixelWidth, (double)height / image.PixelHeight));
            AnnotationRenderer.Draw(dc, shapes);
            dc.Pop();
        }
        result.Render(visual);
        result.Freeze();
        return result;
    }
}
