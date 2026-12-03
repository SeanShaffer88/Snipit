namespace Snipit.Core;

/// <summary>Kinds of annotation shapes the editor can place on a capture.</summary>
public enum EditShapeKind { Pen, Line, Arrow, Rectangle, Ellipse, Highlight, Text, Step, Callout }

/// <summary>
/// One annotation, in image pixel coordinates. Plain data, so documents can be built,
/// undone/redone and inspected headlessly; rendering lives with the UI and the pixel
/// effects (blur, mosaic) live in <see cref="EditEffects"/>.
/// </summary>
public sealed record EditShape(EditShapeKind Kind, double X1, double Y1, double X2, double Y2,
    string Color, double Width, double[]? Points = null, string? Text = null, int Number = 0)
{
    /// <summary>The axis-aligned bounding box, normalised so width and height are never negative.</summary>
    public RectPx Bounds()
    {
        double x = Math.Min(X1, X2), y = Math.Min(Y1, Y2);
        return new RectPx((int)Math.Round(x), (int)Math.Round(y),
            Math.Max(0, (int)Math.Ceiling(Math.Abs(X2 - X1))), Math.Max(0, (int)Math.Ceiling(Math.Abs(Y2 - Y1))));
    }
}
