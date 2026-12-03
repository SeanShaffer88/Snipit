using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// Draws annotations from the shared edit model with one code path for both the live
/// editor canvas and the flattened bitmap that is saved or copied. All coordinates are
/// image pixels.
/// </summary>
internal static class AnnotationRenderer
{
    public static void Draw(DrawingContext dc, IReadOnlyList<EditShape> shapes)
    {
        foreach (var s in shapes) Draw(dc, s);
    }

    public static void Draw(DrawingContext dc, EditShape s)
    {
        var color = Parse(s.Color);
        double w = Math.Max(1, s.Width);
        var p1 = new Point(s.X1, s.Y1);
        var p2 = new Point(s.X2, s.Y2);
        switch (s.Kind)
        {
            case EditShapeKind.Pen:
                if (s.Points is { Length: >= 4 } pts)
                {
                    var geo = new StreamGeometry();
                    using (var g = geo.Open())
                    {
                        g.BeginFigure(new Point(pts[0], pts[1]), false, false);
                        for (int i = 2; i + 1 < pts.Length; i += 2) g.LineTo(new Point(pts[i], pts[i + 1]), true, false);
                    }
                    dc.DrawGeometry(null, Pen(color, w), geo);
                }
                break;
            case EditShapeKind.Line:
                dc.DrawLine(Pen(color, w), p1, p2);
                break;
            case EditShapeKind.Arrow:
                dc.DrawLine(Pen(color, w), p1, p2);
                DrawHead(dc, color, w, p1, p2);
                break;
            case EditShapeKind.Rectangle:
                dc.DrawRectangle(null, Pen(color, w), Bounds(s));
                break;
            case EditShapeKind.Ellipse:
            {
                var b = Bounds(s);
                dc.DrawEllipse(null, Pen(color, w), new Point(b.X + b.Width / 2, b.Y + b.Height / 2), b.Width / 2, b.Height / 2);
                break;
            }
            case EditShapeKind.Highlight:
                dc.DrawRectangle(Fill(color, 90), null, Bounds(s));
                break;
            case EditShapeKind.Text:
                if (!string.IsNullOrEmpty(s.Text))
                    dc.DrawText(Text(s.Text!, w, Fill(color, 255), bold: false), p1);
                break;
            case EditShapeKind.Step:
            {
                double r = 9 + w * 2;
                dc.DrawEllipse(Fill(color, 255), null, p1, r, r);
                var ft = Text(Math.Max(1, s.Number).ToString(CultureInfo.InvariantCulture), w, Fill(InkFor(color), 255), bold: true);
                dc.DrawText(ft, new Point(s.X1 - ft.Width / 2, s.Y1 - ft.Height / 2));
                break;
            }
            case EditShapeKind.Callout:
            {
                dc.DrawLine(Pen(color, w), p1, p2);
                if (!string.IsNullOrEmpty(s.Text))
                {
                    var ft = Text(s.Text!, w, Fill(InkFor(color), 255), bold: false);
                    var box = new Rect(p2.X, p2.Y, ft.Width + 16, ft.Height + 12);
                    dc.DrawRoundedRectangle(Fill(color, 235), null, box, 6, 6);
                    dc.DrawText(ft, new Point(box.X + 8, box.Y + 6));
                }
                break;
            }
        }
    }

    private static Rect Bounds(EditShape s) =>
        new(Math.Min(s.X1, s.X2), Math.Min(s.Y1, s.Y2), Math.Abs(s.X2 - s.X1), Math.Abs(s.Y2 - s.Y1));

    private static void DrawHead(DrawingContext dc, Color color, double width, Point from, Point to)
    {
        var pen = Pen(color, width);
        double len = 10 + width * 2;
        double angle = Math.Atan2(from.Y - to.Y, from.X - to.X);
        double a1 = angle + Math.PI / 6, a2 = angle - Math.PI / 6;
        dc.DrawLine(pen, to, new Point(to.X + len * Math.Cos(a1), to.Y + len * Math.Sin(a1)));
        dc.DrawLine(pen, to, new Point(to.X + len * Math.Cos(a2), to.Y + len * Math.Sin(a2)));
    }

    private static FormattedText Text(string value, double width, Brush brush, bool bold) =>
        new(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
            12 + width * 3, brush, 1.0);

    private static Pen Pen(Color color, double width)
    {
        var p = new Pen(Fill(color, 255), width)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        };
        p.Freeze();
        return p;
    }

    private static Brush Fill(Color color, byte alpha)
    {
        var b = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        b.Freeze();
        return b;
    }

    private static Color Parse(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch (Exception) { return Color.FromRgb(0xE5, 0x48, 0x4D); }
    }

    private static Color InkFor(Color c) =>
        (c.R * 299 + c.G * 587 + c.B * 114) / 1000 >= 140 ? Color.FromRgb(0x11, 0x11, 0x11) : Colors.White;
}
