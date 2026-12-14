using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

internal sealed partial class EditorWindow
{
    private const string FillSizeNotice = "This image is too large for Fill. The limit is 16,777,216 pixels.";
    private int _fillX, _fillY;

    private void StartFill()
    {
        var center = _scroll.TranslatePoint(new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2), _annotation);
        SetFillSeed(double.IsFinite(center.X) ? (int)center.X : 0, double.IsFinite(center.Y) ? (int)center.Y : 0);
        _annotation.Focus();
        ShowFillPosition();
    }

    private void SetFillSeed(int x, int y)
    {
        _fillX = Math.Clamp(x, 0, _session.Width - 1);
        _fillY = Math.Clamp(y, 0, _session.Height - 1);
        _annotation.SetFillMarker(new Point(_fillX + 0.5, _fillY + 0.5));
    }

    private void ShowFillPosition() =>
        _status.Text = $"Fill at ({_fillX}, {_fillY}). Click, or use the arrow keys and press Enter. Esc exits.";

    private void FillFromClick(Point imagePoint)
    {
        if (imagePoint.X < 0 || imagePoint.X >= _session.Width || imagePoint.Y < 0 || imagePoint.Y >= _session.Height)
            return;
        SetFillSeed((int)imagePoint.X, (int)imagePoint.Y);
        ApplyFill();
    }

    private bool FillFromKey(Key key, bool shift)
    {
        if (key == Key.Enter) { ApplyFill(); return true; }
        int step = shift ? 10 : 1;
        switch (key)
        {
            case Key.Left: SetFillSeed(_fillX - step, _fillY); break;
            case Key.Right: SetFillSeed(_fillX + step, _fillY); break;
            case Key.Up: SetFillSeed(_fillX, _fillY - step); break;
            case Key.Down: SetFillSeed(_fillX, _fillY + step); break;
            default: return false;
        }
        _annotation.BringIntoView(new Rect(_fillX, _fillY, 1, 1));
        ShowFillPosition();
        return true;
    }

    private void ApplyFill()
    {
        if (!ContiguousFill.Supports(_session.Width, _session.Height))
        {
            _status.Text = FillSizeNotice;
            return;
        }

        var color = (Color)ColorConverter.ConvertFromString(_color);
        _status.Text = _session.ApplyFill(_fillX, _fillY, color)
            ? "Area filled. Ctrl+Z restores the previous color."
            : "This area already has the selected color.";
    }
}
