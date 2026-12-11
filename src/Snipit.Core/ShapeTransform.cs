namespace Snipit.Core;

/// <summary>Which part of a selected annotation a drag is holding.</summary>
public enum HandleGrip
{
    None,
    Body,
    TopLeft, Top, TopRight,
    Right, BottomRight, Bottom, BottomLeft,
    Left,
    /// <summary>A line or arrow's tail (its first point).</summary>
    Start,
    /// <summary>A line or arrow's head (its second point).</summary>
    End,
}

/// <summary>
/// Object editing for the annotation layer (Core, no Windows): hit-testing which shape a point
/// picks up, which grip a point is over, and where a shape goes when that grip is dragged.
/// The window turns grips into pointer feedback; this owns the numbers, so moving, resizing
/// and deleting annotations can be checked without a display.
/// </summary>
public static class ShapeTransform
{
    /// <summary>How far from a grip, in image pixels, still counts as that grip.</summary>
    public const double GripTolerance = 6;

    /// <summary>Shapes whose extent is a single point on the image (text, step badges).</summary>
    public static bool IsPointLike(EditShape s) => s.Kind is EditShapeKind.Text or EditShapeKind.Step;

    /// <summary>Shapes drawn as one segment between two adjustable ends (line, arrow, callout stem).</summary>
    public static bool IsSegment(EditShape s) => s.Kind is EditShapeKind.Line or EditShapeKind.Arrow;

    /// <summary>Whether the canvas presents two individually editable endpoints.</summary>
    public static bool HasEndpointHandles(EditShape s) => IsSegment(s) || s.Kind == EditShapeKind.Callout;

    /// <summary>
    /// The shape a click at <paramref name="p"/> selects: the topmost (last drawn) shape whose
    /// outline or body is within <paramref name="tolerance"/> of the point. Later shapes win,
    /// matching what the user sees, and a filled shape's interior counts as part of it.
    /// </summary>
    public static int HitTest(IReadOnlyList<EditShape> shapes, double x, double y, double tolerance = 4)
    {
        if (shapes is null) return -1;
        for (int i = shapes.Count - 1; i >= 0; i--)
            if (Contains(shapes[i], x, y, tolerance)) return i;
        return -1;
    }

    /// <summary>Whether a point is on (or inside) one shape, allowing a little slack for thin strokes.</summary>
    public static bool Contains(EditShape s, double x, double y, double tolerance = 4)
    {
        ArgumentNullException.ThrowIfNull(s);
        double t = Math.Max(0, tolerance + Math.Max(0, s.Width) / 2);
        if (IsPointLike(s))
        {
            // Text is laid out from the anchor; a badge is a circle around it. Approximate both
            // generously so the label stays grabbable at any zoom.
            double w = s.Kind == EditShapeKind.Step ? 12 : 40 * Math.Max(1, TextLength(s.Text)) / 4.0;
            double h = 14 + Math.Max(0, s.Width) * 3;
            return x >= s.X1 - t && x <= s.X1 + w + t && y >= s.Y1 - t && y <= s.Y1 + h + t;
        }
        if (s.Kind == EditShapeKind.Callout)
        {
            // The callout is a stem plus a label box at its end; either picks it up.
            var box = CalloutBox(s);
            if (x >= box.X - t && x <= box.Right + t && y >= box.Y - t && y <= box.Bottom + t) return true;
            return SegmentDistance(s.X1, s.Y1, s.X2, s.Y2, x, y) <= t;
        }
        if (HasEndpointHandles(s)) return SegmentDistance(s.X1, s.Y1, s.X2, s.Y2, x, y) <= t;
        if (s.Kind == EditShapeKind.Pen) return PolygonDistance(s.Points, x, y) <= t;

        // Rectangle, ellipse, highlight: the outline, plus the interior for a filled shape.
        var b = Normalised(s);
        if (s.Kind == EditShapeKind.Rectangle || s.Kind == EditShapeKind.Highlight) return PointIn(b, x, y, t);
        return PointIn(b, x, y, 0) && !InsideInnerEllipse(b, x, y, t);
    }

    /// <summary>The bounding box of a shape, normalised from its two ends.</summary>
    public static RectPx Normalised(EditShape s)
    {
        double x1 = Math.Min(s.X1, s.X2), y1 = Math.Min(s.Y1, s.Y2);
        return new RectPx((int)Math.Floor(x1), (int)Math.Floor(y1),
            Math.Max(1, (int)Math.Ceiling(Math.Abs(s.X2 - s.X1))), Math.Max(1, (int)Math.Ceiling(Math.Abs(s.Y2 - s.Y1))));
    }

    /// <summary>The label box a callout's text occupies, in image pixels.</summary>
    public static RectPx CalloutBox(EditShape s)
    {
        double height = 14 + Math.Max(0, s.Width) * 3;
        double width = Math.Max(40, 8 * Math.Max(1, TextLength(s.Text))) + 16;
        return new RectPx((int)Math.Round(s.X2), (int)Math.Round(s.Y2), (int)Math.Ceiling(width), (int)Math.Ceiling(height));
    }

    /// <summary>
    /// The grip a point is over: the segment ends for a line/arrow, the eight box handles for a
    /// shape with an extent, and the body when the point is on the shape but away from a grip.
    /// </summary>
    public static HandleGrip GripAt(EditShape s, double x, double y, double tolerance = GripTolerance)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (HasEndpointHandles(s))
        {
            if (Near(s.X1, s.Y1, x, y, tolerance)) return HandleGrip.Start;
            if (Near(s.X2, s.Y2, x, y, tolerance)) return HandleGrip.End;
            return Contains(s, x, y, tolerance) ? HandleGrip.Body : HandleGrip.None;
        }
        var b = IsPointLike(s) ? AnchorBox(s) : Normalised(s);
        // Corners before edges: a point near a corner is a corner drag.
        if (Near(b.X, b.Y, x, y, tolerance)) return HandleGrip.TopLeft;
        if (Near(b.Right, b.Y, x, y, tolerance)) return HandleGrip.TopRight;
        if (Near(b.Right, b.Bottom, x, y, tolerance)) return HandleGrip.BottomRight;
        if (Near(b.X, b.Bottom, x, y, tolerance)) return HandleGrip.BottomLeft;
        if (Near(b.X + b.Width / 2.0, b.Y, x, y, tolerance)) return HandleGrip.Top;
        if (Near(b.Right, b.Y + b.Height / 2.0, x, y, tolerance)) return HandleGrip.Right;
        if (Near(b.X + b.Width / 2.0, b.Bottom, x, y, tolerance)) return HandleGrip.Bottom;
        if (Near(b.X, b.Y + b.Height / 2.0, x, y, tolerance)) return HandleGrip.Left;
        return Contains(s, x, y, tolerance) ? HandleGrip.Body : HandleGrip.None;
    }

    /// <summary>Moves a shape by a device-independent delta (already converted to image pixels).</summary>
    public static EditShape Move(EditShape s, double dx, double dy)
    {
        ArgumentNullException.ThrowIfNull(s);
        double[]? points = s.Points is { Length: > 0 } p ? (double[])p.Clone() : null;
        if (points is not null)
            for (int i = 0; i + 1 < points.Length; i += 2) { points[i] += dx; points[i + 1] += dy; }
        return s with { X1 = s.X1 + dx, Y1 = s.Y1 + dy, X2 = s.X2 + dx, Y2 = s.Y2 + dy, Points = points };
    }

    /// <summary>
    /// Resizes a shape by dragging one grip to a point. A segment's ends are moved by
    /// <see cref="HandleGrip.Start"/> / <see cref="HandleGrip.End"/>; a box keeps the opposite
    /// edge still. The result is clamped to <paramref name="bounds"/> (the capture) when given,
    /// and never collapses to nothing.
    /// </summary>
    public static EditShape Resize(EditShape s, HandleGrip grip, double x, double y, RectPx? bounds = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (HasEndpointHandles(s) && grip is HandleGrip.Start or HandleGrip.End)
        {
            var moved = grip == HandleGrip.Start ? s with { X1 = x, Y1 = y } : s with { X2 = x, Y2 = y };
            return Clamp(moved, bounds);
        }
        if (UsesPointHandles(s) && grip == HandleGrip.Body) return Move(s, x - s.X1, y - s.Y1);

        var b = IsPointLike(s) ? AnchorBox(s) : Normalised(s);
        double left = b.X, top = b.Y, right = b.Right, bottom = b.Bottom;
        switch (grip)
        {
            case HandleGrip.TopLeft: left = x; top = y; break;
            case HandleGrip.Top: top = y; break;
            case HandleGrip.TopRight: right = x; top = y; break;
            case HandleGrip.Right: right = x; break;
            case HandleGrip.BottomRight: right = x; bottom = y; break;
            case HandleGrip.Bottom: bottom = y; break;
            case HandleGrip.BottomLeft: left = x; bottom = y; break;
            case HandleGrip.Left: left = x; break;
            default: return s;
        }
        var box = new RectPx((int)Math.Round(Math.Min(left, right)), (int)Math.Round(Math.Min(top, bottom)),
                             Math.Max(1, (int)Math.Round(Math.Abs(right - left))), Math.Max(1, (int)Math.Round(Math.Abs(bottom - top))));
        if (bounds is { } area && !area.IsEmpty) box = ClampBox(box, area);
        double[]? points = s.Points;
        if (s.Kind == EditShapeKind.Pen && points is not null)
        {
            points = (double[])points.Clone();
            // A straight stroke has no extent along one axis. Center that axis if resized.
            var extentX = Math.Abs(s.X2 - s.X1);
            var extentY = Math.Abs(s.Y2 - s.Y1);
            for (int i = 0; i + 1 < points.Length; i += 2)
            {
                points[i] = box.X + (extentX == 0 ? 0.5 : (points[i] - Math.Min(s.X1, s.X2)) / extentX) * box.Width;
                points[i + 1] = box.Y + (extentY == 0 ? 0.5 : (points[i + 1] - Math.Min(s.Y1, s.Y2)) / extentY) * box.Height;
            }
        }
        return s with { X1 = box.X, Y1 = box.Y, X2 = box.Right, Y2 = box.Bottom, Points = points };
    }

    /// <summary>The grip a pointer should show for, as a readable name (status text and tests).</summary>
    public static string Describe(HandleGrip grip) => grip switch
    {
        HandleGrip.Body => "move",
        HandleGrip.Start => "tail",
        HandleGrip.End => "head",
        HandleGrip.None => "",
        _ => "resize",
    };

    // ---- helpers --------------------------------------------------------------------------------

    private static bool UsesPointHandles(EditShape s) => IsPointLike(s);

    /// <summary>A one-point shape's grab box: the badge, or the text's first line.</summary>
    private static RectPx AnchorBox(EditShape s) =>
        s.Kind == EditShapeKind.Step
            ? new RectPx((int)Math.Round(s.X1 - 10), (int)Math.Round(s.Y1 - 10), 20, 20)
            : new RectPx((int)Math.Round(s.X1), (int)Math.Round(s.Y1), 120, (int)Math.Ceiling(14 + Math.Max(0, s.Width) * 3));

    private static EditShape Clamp(EditShape s, RectPx? bounds)
    {
        if (bounds is not { } area || area.IsEmpty) return s;
        double x1 = Math.Clamp(s.X1, area.X, area.Right), y1 = Math.Clamp(s.Y1, area.Y, area.Bottom);
        double x2 = Math.Clamp(s.X2, area.X, area.Right), y2 = Math.Clamp(s.Y2, area.Y, area.Bottom);
        return s with { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
    }

    private static RectPx ClampBox(RectPx box, RectPx area)
    {
        var hit = box.Intersect(area);
        return hit.IsEmpty ? box : hit;
    }

    private static bool Near(double ax, double ay, double x, double y, double tolerance) =>
        Math.Abs(ax - x) <= tolerance && Math.Abs(ay - y) <= tolerance;

    private static bool PointIn(RectPx b, double x, double y, double slack) =>
        x >= b.X - slack && x <= b.Right + slack && y >= b.Y - slack && y <= b.Bottom + slack;

    private static bool InsideInnerEllipse(RectPx b, double x, double y, double ring)
    {
        double rx = b.Width / 2.0 - ring, ry = b.Height / 2.0 - ring;
        if (rx <= 0 || ry <= 0) return false;
        double dx = (x - (b.X + b.Width / 2.0)) / rx, dy = (y - (b.Y + b.Height / 2.0)) / ry;
        return dx * dx + dy * dy < 1;
    }

    private static double SegmentDistance(double x1, double y1, double x2, double y2, double px, double py)
    {
        double dx = x2 - x1, dy = y2 - y1;
        double lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 0.0001) return Math.Sqrt((px - x1) * (px - x1) + (py - y1) * (py - y1));
        double t = Math.Clamp(((px - x1) * dx + (py - y1) * dy) / lengthSquared, 0, 1);
        double cx = x1 + t * dx, cy = y1 + t * dy;
        return Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
    }

    private static double PolygonDistance(double[]? points, double x, double y)
    {
        if (points is null || points.Length < 4) return double.MaxValue;
        double best = double.MaxValue;
        for (int i = 0; i + 3 < points.Length; i += 2)
            best = Math.Min(best, SegmentDistance(points[i], points[i + 1], points[i + 2], points[i + 3], x, y));
        return best;
    }

    private static int TextLength(string? text) => string.IsNullOrEmpty(text) ? 0 : text.Length;
}
