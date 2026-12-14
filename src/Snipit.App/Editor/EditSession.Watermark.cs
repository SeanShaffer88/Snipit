using Snipit.Core;

namespace Snipit;

internal sealed partial class EditSession
{
    internal bool ApplyTextWatermark(WatermarkOptions options)
    {
        var layout = TextWatermark.Create(_w, _h, options);
        if (layout is null) return false;
        var color = options.Color;
        var next = WatermarkBlend.Create(_base, layout.Coverage(), color.R, color.G, color.B, options.Opacity);
        if (next is null) return false;
        var bitmap = MakeBitmap(next, _w, _h);

        // The watermark changes only the current base. Existing redaction is already baked
        // into that base, and the annotation objects do not need to be flattened.
        Push();
        _base = next;
        BaseBitmap = bitmap;
        Changed?.Invoke();
        return true;
    }
}
