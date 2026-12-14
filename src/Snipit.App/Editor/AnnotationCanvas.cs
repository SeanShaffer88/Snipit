using System.Windows;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// The annotation layer over the capture: committed shapes, the in-progress one, and the
/// selection chrome (an outline with eight grips, or two ends for a line/arrow). It draws in
/// image-pixel space, exactly like the flattening pass, so what is selected on screen is what
/// is saved.
/// </summary>
internal sealed class AnnotationCanvas : FrameworkElement
{
    private IReadOnlyList<EditShape> _shapes = Array.Empty<EditShape>();
    private EditShape? _live;
    private int _selected = -1;
    private Point? _fillMarker;

    public AnnotationCanvas() => IsHitTestVisible = true;

    /// <summary>Colour and weight of the selection chrome: the theme's accent so it never reads as an annotation.</summary>
    public Brush ChromeBrush { get; set; } = TesselTheme.Focus;

    /// <summary>Size of a grip square, in image pixels (scaled with the zoom, so it stays grabbable).</summary>
    public double GripSize { get; set; } = 7;

    public void SetShapes(IReadOnlyList<EditShape> shapes)
    {
        _shapes = shapes;
        if (_selected >= _shapes.Count) _selected = -1;
        InvalidateVisual();
    }

    public void SetLive(EditShape? shape)
    {
        _live = shape;
        InvalidateVisual();
    }

    public void SetFillMarker(Point? point)
    {
        _fillMarker = point;
        InvalidateVisual();
    }

    public void SetSelected(int index)
    {
        _selected = index;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        // A bare FrameworkElement has no hit surface on the unpainted parts of the image.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        AnnotationRenderer.Draw(dc, _shapes);
        if (_live is not null) AnnotationRenderer.Draw(dc, _live);
        if (_selected >= 0 && _selected < _shapes.Count) DrawChrome(dc, _shapes[_selected]);
        if (_fillMarker is Point center)
        {
            // This cursor is view chrome only; it is never written into the image.
            double arm = Math.Max(3, GripSize);
            var outer = new Pen(Brushes.Black, arm * 0.55);
            var inner = new Pen(Brushes.White, arm * 0.2);
            foreach (var pen in new[] { outer, inner })
            {
                dc.DrawLine(pen, new Point(center.X - arm, center.Y), new Point(center.X + arm, center.Y));
                dc.DrawLine(pen, new Point(center.X, center.Y - arm), new Point(center.X, center.Y + arm));
            }
        }
    }

    private void DrawChrome(DrawingContext dc, EditShape s)
    {
        var accent = ChromeBrush;
        var dash = new Pen(accent, Math.Max(1, 1.2))
        {
            DashStyle = new DashStyle(new double[] { 4, 3 }, 0),
            DashCap = PenLineCap.Flat,
        };
        dash.Freeze();
        var fill = Brushes.White;
        double g = Math.Max(3, GripSize);

        void Grip(double x, double y)
        {
            var r = new Rect(x - g / 2, y - g / 2, g, g);
            dc.DrawRectangle(fill, new Pen(accent, 1), r);
        }

        if (ShapeTransform.HasEndpointHandles(s))
        {
            dc.DrawLine(dash, new Point(s.X1, s.Y1), new Point(s.X2, s.Y2));
            Grip(s.X1, s.Y1);
            Grip(s.X2, s.Y2);
            return;
        }
        var b = ShapeTransform.IsPointLike(s) ? ShapeTransform.CalloutBox(s) : ShapeTransform.Normalised(s);
        if (s.Kind == EditShapeKind.Step) b = new RectPx((int)(s.X1 - 12), (int)(s.Y1 - 12), 24, 24);
        dc.DrawRectangle(null, dash, new Rect(b.X, b.Y, b.Width, b.Height));
        Grip(b.X, b.Y); Grip(b.X + b.Width / 2.0, b.Y); Grip(b.Right, b.Y);
        Grip(b.Right, b.Y + b.Height / 2.0); Grip(b.Right, b.Bottom);
        Grip(b.X + b.Width / 2.0, b.Bottom); Grip(b.X, b.Bottom); Grip(b.X, b.Y + b.Height / 2.0);
    }
}
