using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
using Snipit.Native;
namespace Snipit;

/// <summary>EditorWindow — canvas part. Split from EditorWindow.cs; a pure move, no behavior change.</summary>
internal sealed partial class EditorWindow
{
    // ---- interaction ---------------------------------------------------------------------------

    private void OnCanvasDown(object sender, MouseButtonEventArgs e)
    {
        if (_textBox is not null) { CommitText(); return; }
        _annotation.Focus();
        var img = e.GetPosition(_annotation);   // the layer's space is image pixels
        _dragOrigin = img;
        _dragChanged = false;

        // A tool draws new shapes; with no tool, the canvas is an object editor.
        if (_tool != EditTool.None)
        {
            Select(-1);
            if (_tool == EditTool.Fill) { FillFromClick(img); e.Handled = true; return; }
            if (_tool == EditTool.Step)
            {
                _session.Add(new EditShape(EditShapeKind.Step, img.X, img.Y, img.X, img.Y, _color, _width, Number: _session.NextStep));
                return;
            }
            if (_tool == EditTool.Text) { OpenTextEditor(_viewport.ToStage(img.X, img.Y), null); return; }
            _live = _tool is EditTool.Crop or EditTool.Blur or EditTool.Pixelate or EditTool.Redact
                ? new EditShape(EditShapeKind.Rectangle, img.X, img.Y, img.X, img.Y, _tool == EditTool.Redact ? "#111111" : _color, 1)
                : new EditShape(KindOf(_tool), img.X, img.Y, img.X, img.Y, _color, _width);
            if (_tool == EditTool.Pen) _live = ExtendPen(_live, img);
            _annotation.CaptureMouse();
            _annotation.SetLive(_live);
            return;
        }

        // Pointer: pick up a shape (the one already selected wins, so its grips stay usable).
        // Tolerances are given in image pixels, so they hold their on-screen size at every zoom.
        double gripPixels = Math.Max(ShapeTransform.GripTolerance, _annotation.GripSize);
        if (_selected >= 0 && _selected < _session.Shapes.Count)
        {
            var grip = ShapeTransform.GripAt(_session.Shapes[_selected], img.X, img.Y, gripPixels);
            if (grip != HandleGrip.None)
            {
                _grip = grip;
                _dragStart = _session.Shapes[_selected];
                _session.BeginGesture();
                _annotation.CaptureMouse();
                return;
            }
        }
        int hit = ShapeTransform.HitTest(_session.Shapes, img.X, img.Y, Math.Max(3, gripPixels / 2));
        if (hit < 0) { Select(-1); return; }
        if (e.ClickCount == 2 && _session.Shapes[hit].Kind is EditShapeKind.Text or EditShapeKind.Callout)
        {
            Select(hit);
            EditTextOf(hit);
            return;
        }
        Select(hit);
        _grip = HandleGrip.Body;
        _dragStart = _session.Shapes[hit];
        _session.BeginGesture();
        _annotation.CaptureMouse();
    }

    private void OnCanvasMove(object sender, MouseEventArgs e)
    {
        if (_panning)
        {
            var now = e.GetPosition(this);
            _viewport.Pan(now.X - _panOrigin.X, now.Y - _panOrigin.Y);
            _panOrigin = now;
            return;
        }
        var img = e.GetPosition(_annotation);
        if (_live is not null && _tool != EditTool.None)
        {
            _live = _tool == EditTool.Pen ? ExtendPen(_live, img) : _live with { X2 = img.X, Y2 = img.Y };
            _annotation.SetLive(_live);
            return;
        }
        if (_dragStart is null || _selected < 0) { UpdateCursor(img); return; }
        var at = img;
        double dx = at.X - _dragOrigin.X, dy = at.Y - _dragOrigin.Y;
        if (!_dragChanged && Math.Abs(dx) < 1 && Math.Abs(dy) < 1) return;   // ignore sub-pixel jitter
        _dragChanged = true;
        var bounds = new RectPx(0, 0, _viewport.ImageWidth, _viewport.ImageHeight);
        var moved = _grip == HandleGrip.Body
            ? ShapeTransform.Move(_dragStart, dx, dy)
            : ShapeTransform.Resize(_dragStart, _grip, at.X, at.Y, bounds);
        _session.LiveReplace(_selected, moved);
    }

    private void OnCanvasUp(object sender, MouseButtonEventArgs e)
    {
        if (_panning) { EndPan(); return; }
        if (_annotation.IsMouseCaptured) _annotation.ReleaseMouseCapture();
        if (_live is not null && _tool != EditTool.None)
        {
            var at = e.GetPosition(_annotation);
            var live = _tool == EditTool.Pen ? ExtendPen(_live, at) : _live with { X2 = at.X, Y2 = at.Y };
            CancelLive();
            var bounds = live.Bounds();
            if (_tool == EditTool.Crop)
            {
                if (_session.ApplyCrop(bounds)) _status.Text = "Image cropped. Ctrl+Z restores the full image.";
                return;
            }
            if (_tool == EditTool.Redact)
            {
                if (_session.ApplyRedaction(bounds))
                    _status.Text = "Area covered with black. Ctrl+Z restores the previous image.";
                return;
            }
            if (_tool is EditTool.Blur or EditTool.Pixelate)
            {
                if (bounds.Width >= 4 && bounds.Height >= 4)
                {
                    // The pixel tools bake into the base image; they are not annotations.
                    if (_tool == EditTool.Blur) _session.ApplyBlur(bounds, Math.Max(2, (int)_width * 3));
                    else _session.ApplyPixelate(bounds, Math.Max(4, (int)_width * 4));
                    _status.Text = _tool == EditTool.Blur ? "Region blurred." : "Region pixelated.";
                }
                return;
            }
            if (bounds.Width < 2 && bounds.Height < 2) return;
            if (_tool == EditTool.Callout)
            {
                OpenTextEditor(StagePointOf(live), live);
                return;
            }
            _session.Add(live);
            Select(_session.Shapes.Count - 1);
            return;
        }
        if (_dragStart is null) return;
        _dragStart = null;
        _grip = HandleGrip.None;
        if (!_dragChanged) { _session.CommitGesture(false); _status.Text = SelectionStatus(); return; }
        _session.CommitGesture(true);
        _status.Text = SelectionStatus();
    }

    private void OnCanvasMiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        _panOrigin = e.GetPosition(this);
        _panning = true;
        _annotation.CaptureMouse();
        _annotation.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private void OnCanvasMiddleUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !_panning) return;
        EndPan();
        e.Handled = true;
    }

    private void EndPan()
    {
        _panning = false;
        if (_annotation.IsMouseCaptured) _annotation.ReleaseMouseCapture();
        _annotation.Cursor = _tool == EditTool.None ? Cursors.Arrow : Cursors.Cross;
    }

    private void UpdateCursor(Point onCanvas)
    {
        if (_tool != EditTool.None) return;
        var img = onCanvas;   // the layer's own coordinates are image pixels
        // Grips are drawn at a constant on-screen size, so a hover must use that same size in
        // image pixels — at 400% a grip is a quarter of the image pixels it is at 100%.
        double gripPixels = Math.Max(ShapeTransform.GripTolerance, _annotation.GripSize);
        HandleGrip grip = _selected >= 0 && _selected < _session.Shapes.Count
            ? ShapeTransform.GripAt(_session.Shapes[_selected], img.X, img.Y, gripPixels)
            : HandleGrip.None;
        _annotation.Cursor = grip switch
        {
            HandleGrip.Body => Cursors.SizeAll,
            HandleGrip.Start or HandleGrip.End => Cursors.Cross,
            HandleGrip.TopLeft or HandleGrip.BottomRight => Cursors.SizeNWSE,
            HandleGrip.TopRight or HandleGrip.BottomLeft => Cursors.SizeNESW,
            HandleGrip.Top or HandleGrip.Bottom => Cursors.SizeNS,
            HandleGrip.Left or HandleGrip.Right => Cursors.SizeWE,
            _ => ShapeTransform.HitTest(_session.Shapes, img.X, img.Y, 4) >= 0 ? Cursors.Hand : Cursors.Arrow,
        };
    }

    private static EditShapeKind KindOf(EditTool tool) => tool switch
    {
        EditTool.Arrow => EditShapeKind.Arrow,
        EditTool.Line => EditShapeKind.Line,
        EditTool.Rect => EditShapeKind.Rectangle,
        EditTool.Ellipse => EditShapeKind.Ellipse,
        EditTool.Pen => EditShapeKind.Pen,
        EditTool.Highlight => EditShapeKind.Highlight,
        EditTool.Callout => EditShapeKind.Callout,
        _ => EditShapeKind.Line,
    };

    private EditShape ExtendPen(EditShape stroke, Point at)
    {
        double x = Math.Clamp(at.X, 0, _session.Width), y = Math.Clamp(at.Y, 0, _session.Height);
        if (_penPoints.Count > 0)
        {
            double dx = x - _penPoints[^2], dy = y - _penPoints[^1];
            if (dx * dx + dy * dy < 1) return stroke;
            // Long gestures keep a bounded preview and a bounded editable stroke.
            if (_penPoints.Count >= MaxPenPoints * 2)
            {
                _penPoints[^2] = x;
                _penPoints[^1] = y;
            }
            else { _penPoints.Add(x); _penPoints.Add(y); }
        }
        else { _penPoints.Add(x); _penPoints.Add(y); }

        return stroke with
        {
            X1 = Math.Min(stroke.X1, x), Y1 = Math.Min(stroke.Y1, y),
            X2 = Math.Max(stroke.X2, x), Y2 = Math.Max(stroke.Y2, y),
            Points = _penPoints.ToArray(),
        };
    }

    private void CancelLive()
    {
        if (_annotation.IsMouseCaptured && !_panning) _annotation.ReleaseMouseCapture();
        _live = null;
        _penPoints.Clear();
        _annotation.SetLive(null);
    }

    // ---- selection ------------------------------------------------------------------------------

    private void Select(int index)
    {
        _selected = index;
        _annotation.SetSelected(index);
        _deleteBtn.IsEnabled = index >= 0;
        if (index >= 0 && index < _session.Shapes.Count) _status.Text = SelectionStatus();
    }

    private string SelectionStatus()
    {
        if (_selected < 0 || _selected >= _session.Shapes.Count) return ToolStatus(_tool);
        var s = _session.Shapes[_selected];
        string kind = ShapeTransform.IsSegment(s) ? "line" : s.Kind.ToString().ToLowerInvariant();
        return $"Selected {kind} — drag to move, drag a handle to resize, Delete removes it.";
    }

    private void DeleteSelected()
    {
        if (_selected < 0) return;
        if (_session.Delete(_selected))
        {
            _status.Text = "Annotation deleted. Ctrl+Z restores it.";
            Select(-1);
        }
    }

    private void SelectNext(int direction)
    {
        int count = _session.Shapes.Count;
        if (count == 0) return;
        int next = _selected < 0 ? (direction > 0 ? 0 : count - 1) : (_selected + direction + count) % count;
        Select(next);
    }

    private void Nudge(double dx, double dy)
    {
        if (_selected < 0 || _selected >= _session.Shapes.Count) return;
        var shape = ShapeTransform.Move(_session.Shapes[_selected], dx, dy);
        _session.Replace(_selected, shape);
    }

}
