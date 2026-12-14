using System.Windows;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

internal enum StripCutResult { Applied, InvalidRange, TouchesAnnotation, UnsupportedAnnotations, Failed }

/// <summary>Plan editable annotations before any base pixels are allocated or replaced.</summary>
internal static class AnnotationStripCut
{
    private const int MaxShapes = 4000;
    private const int MaxPointCoordinates = 200_000;
    private const int MaxTextCharacters = 64_000;

    // Include one pixel for fractional rendering at the seam. This is deliberately conservative.
    private const double SeamMargin = 1;

    internal static StripCutResult TryMap(IReadOnlyList<EditShape> shapes, int width, int height,
        int newWidth, int newHeight, StripAxis axis, int first, int last, out EditShape[] mapped)
    {
        mapped = [];
        if (shapes.Count > MaxShapes) return StripCutResult.UnsupportedAnnotations;
        long pointCount = 0, textLength = 0;
        var sourceLimit = EditorDocument.CoordinateLimit(width, height);
        foreach (var shape in shapes)
        {
            pointCount += shape.Points?.Length ?? 0;
            textLength += shape.Text?.Length ?? 0;
            if (pointCount > MaxPointCoordinates || textLength > MaxTextCharacters || !CheckGeometry(shape, sourceLimit))
                return StripCutResult.UnsupportedAnnotations;
        }

        bool rows = axis == StripAxis.Rows;
        int start = first - 1, end = last, count = end - start;
        double newLimit = EditorDocument.CoordinateLimit(newWidth, newHeight);
        var result = new EditShape[shapes.Count];
        for (int i = 0; i < shapes.Count; i++)
        {
            var shape = shapes[i];
            // Render bounds account for the real font glyphs, arrowheads, callout boxes and
            // stroke widths, rather than guessing that the two stored anchors define the ink.
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
                AnnotationRenderer.Draw(dc, shape);
            Rect paint = drawing.Bounds;
            double a = rows ? shape.Y1 : shape.X1, b = rows ? shape.Y2 : shape.X2;
            double low = Math.Min(a, b), high = Math.Max(a, b);
            if (!paint.IsEmpty)
            {
                low = Math.Min(low, rows ? paint.Top : paint.Left);
                high = Math.Max(high, rows ? paint.Bottom : paint.Right);
            }
            // Include each editable point even when it does not make visible ink.
            if (shape.Points is { } points)
                for (int j = rows ? 1 : 0; j < points.Length; j += 2)
                {
                    low = Math.Min(low, points[j]);
                    high = Math.Max(high, points[j]);
                }
            if (!double.IsFinite(low) || !double.IsFinite(high)) return StripCutResult.UnsupportedAnnotations;
            if (high + SeamMargin <= start)
                result[i] = shape;
            else if (low - SeamMargin >= end)
                result[i] = ShapeTransform.Move(shape, rows ? 0 : -count, rows ? -count : 0);
            else
                return StripCutResult.TouchesAnnotation;
            if (!CheckGeometry(result[i], newLimit)) return StripCutResult.UnsupportedAnnotations;
        }

        mapped = result;
        return StripCutResult.Applied;
    }

    private static bool CheckGeometry(EditShape shape, double limit)
    {
        bool Coordinate(double value) => double.IsFinite(value) && Math.Abs(value) <= limit;
        return shape.Kind is EditShapeKind.Pen or EditShapeKind.Line or EditShapeKind.Arrow or EditShapeKind.Rectangle
                or EditShapeKind.Ellipse or EditShapeKind.Highlight or EditShapeKind.Text or EditShapeKind.Step or EditShapeKind.Callout
            && double.IsFinite(shape.Width) && shape.Width is >= 0.1 and <= 1024
            && Coordinate(shape.X1) && Coordinate(shape.X2) && Coordinate(shape.Y1) && Coordinate(shape.Y2)
            && (shape.Points is not { } points || points.Length % 2 == 0 && points.All(Coordinate));
    }
}
