using System.Windows;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

/// <summary>The annotation layer over the capture: committed shapes plus the in-progress shape, drawn in image pixels.</summary>
internal sealed class AnnotationCanvas : FrameworkElement
{
    private IReadOnlyList<EditShape> _shapes = Array.Empty<EditShape>();
    private EditShape? _live;

    public AnnotationCanvas() => IsHitTestVisible = true;

    public void SetShapes(IReadOnlyList<EditShape> shapes)
    {
        _shapes = shapes;
        InvalidateVisual();
    }

    public void SetLive(EditShape? shape)
    {
        _live = shape;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        AnnotationRenderer.Draw(dc, _shapes);
        if (_live is not null) AnnotationRenderer.Draw(dc, _live);
    }
}
