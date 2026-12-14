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

/// <summary>EditorWindow — view part. Split from EditorWindow.cs; a pure move, no behavior change.</summary>
internal sealed partial class EditorWindow
{
    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        if (_textBox is not null) return;   // the text box owns its keys
        if (_tool == EditTool.Fill && ReferenceEquals(e.OriginalSource, _annotation)
            && (Keyboard.Modifiers & ~ModifierKeys.Shift) == ModifierKeys.None && FillFromKey(e.Key, shift))
        {
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Escape:
                if (_live is not null) { CancelLive(); e.Handled = true; return; }
                if (_tool != EditTool.None) { SetTool(EditTool.None); e.Handled = true; return; }
                if (_selected >= 0) { Select(-1); e.Handled = true; return; }
                Close();
                e.Handled = true;
                return;
            case Key.Z when ctrl:
                if (shift) _session.Redo(); else _session.Undo();
                Select(Math.Min(_selected, _session.Shapes.Count - 1));
                e.Handled = true;
                return;
            case Key.Y when ctrl:
                _session.Redo();
                e.Handled = true;
                return;
            case Key.Delete or Key.Back when _selected >= 0 && _annotation.IsKeyboardFocused:
                DeleteSelected();
                e.Handled = true;
                return;
            case Key.F6 when !ctrl:
                if (_session.Shapes.Count == 0) return;
                _annotation.Focus();
                SelectNext(shift ? -1 : 1);
                e.Handled = true;
                return;
            case Key.Left or Key.Right or Key.Up or Key.Down when _selected >= 0 && _annotation.IsKeyboardFocused:
            {
                double step = shift ? 10 : 1;
                if (e.Key == Key.Left) Nudge(-step, 0);
                else if (e.Key == Key.Right) Nudge(step, 0);
                else if (e.Key == Key.Up) Nudge(0, -step);
                else Nudge(0, step);
                e.Handled = true;
                return;
            }
            case Key.D0 or Key.NumPad0 when ctrl:
                _viewport.Fit();
                e.Handled = true;
                return;
            case Key.D1 or Key.NumPad1 when ctrl:
                _viewport.ActualSize();
                e.Handled = true;
                return;
            case Key.OemPlus or Key.Add when ctrl:
                _viewport.ZoomStep(1);
                e.Handled = true;
                return;
            case Key.OemMinus or Key.Subtract when ctrl:
                _viewport.ZoomStep(-1);
                e.Handled = true;
                return;
        }
    }

    private void OnZoomChanged()
    {
        // Grips and hit tolerances are sized in image pixels; keep them a constant on-screen size.
        // The field is checked because the viewport can raise this while the window is built.
        if (_annotation is not null)
        {
            _annotation.GripSize = GripPixels();
            if (_tool == EditTool.Fill) SetFillSeed(_fillX, _fillY);
        }
        UpdateZoomLabel();
    }

    private void UpdateZoomLabel()
    {
        if (_fitBtn is null || _zoomLabel is null) return;
        int percent = (int)Math.Round(_viewport.Zoom * 100);
        _zoomLabel.Text = percent + "%";
        _fitBtn.FontWeight = _viewport.IsFit ? FontWeights.Bold : FontWeights.Normal;
        _actualBtn.FontWeight = Math.Abs(percent - 100) < 1 ? FontWeights.Bold : FontWeights.Normal;
    }

    // ---- session wiring -------------------------------------------------------------------------

    private void RefreshFromSession()
    {
        bool resized = _viewport.ImageWidth != _session.Width || _viewport.ImageHeight != _session.Height;
        _image.Source = _session.BaseBitmap;
        if (resized) _sized = false;
        SizeStageForCapture();
        if (resized && _refitOnResize) _viewport.Fit();
        if (resized && _tool == EditTool.Fill) SetFillSeed(_fillX, _fillY);
        RefreshShapes();
        _undoBtn.IsEnabled = _session.CanUndo;
        _redoBtn.IsEnabled = _session.CanRedo;
    }

    private void RefreshShapes()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double scale = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        bool changed = Math.Abs(scale - _viewport.DisplayScale) > 0.0001;
        _viewport.SetDisplayScale(scale);
        if (changed) { _viewport.SetImage(_session.Width, _session.Height, _session.BaseBitmap.DpiX); ApplyAnnotationScale(); }
        _annotation.SetShapes(_session.Shapes);
        _annotation.SetSelected(_selected >= 0 && _selected < _session.Shapes.Count ? _selected : -1);
        UpdateZoomLabel();
    }

    /// <summary>The capture is sized once, when the window first has a layout to fit it into.</summary>
    private void SizeStageForCapture()
    {
        if (_sized) return;
        // The scale must be known before the stage is sized: the window's DPI is available from
        // the first layout pass, and Loaded sets it again for the per-monitor case.
        var dpi = VisualTreeHelper.GetDpi(this);
        if (dpi.DpiScaleX > 0) _viewport.SetDisplayScale(dpi.DpiScaleX);
        _sized = true;
        _viewport.SetImage(_session.Width, _session.Height, _session.BaseBitmap.DpiX);
        ApplyAnnotationScale();
        _annotation.GripSize = GripPixels();
    }

    /// <summary>
    /// The annotation layer covers the whole capture at image-pixel coordinates; it is laid out
    /// at full size and scaled down by the display factor so it lands exactly on the image.
    /// </summary>
    private void ApplyAnnotationScale()
    {
        double scale = Math.Max(0.0001, _viewport.DisplayScale);
        _annotation.Width = _session.Width;
        _annotation.Height = _session.Height;
        _annotation.LayoutTransform = new ScaleTransform(1 / scale, 1 / scale);
    }

    /// <summary>
    /// A grip's size in image pixels that keeps it a constant size on screen at any zoom: the
    /// layer is shown at <c>image px × zoom</c> device-independent units, so 7 units across means
    /// 7 ÷ zoom image pixels.
    /// </summary>
    private double GripPixels() => Math.Max(1.5, 7 / Math.Max(0.05, _viewport.Zoom));

}
