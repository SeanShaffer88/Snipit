using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

internal sealed partial class EditSession
{
    internal StripCutResult ApplyStripCut(StripAxis axis, int first, int last)
    {
        if (!ImageStripCut.TryGetOutput(_w, _h, axis, first, last, out int width, out int height))
            return StripCutResult.InvalidRange;
        var plan = AnnotationStripCut.TryMap(_shapes, _w, _h, width, height, axis, first, last, out var shapes);
        if (plan != StripCutResult.Applied) return plan;

        // Use only the current baked base, never its pre-redaction undo buffer or a flattened view.
        byte[] pixels = ImageStripCut.Remove(_base, _w, _h, axis, first, last);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();

        Push();
        _base = pixels;
        _w = width;
        _h = height;
        _shapes.Clear();
        _shapes.AddRange(shapes);
        BaseBitmap = bitmap;
        Changed?.Invoke();
        return StripCutResult.Applied;
    }
}
