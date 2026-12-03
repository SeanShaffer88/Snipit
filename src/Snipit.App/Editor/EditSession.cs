using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// One open capture in the editor: the base pixels plus the annotation list. Every
/// committed change pushes an undo memento (bounded); pixel effects are baked into the
/// base through <see cref="EditEffects"/>, annotations stay vector until save or copy
/// flattens the two together.
/// </summary>
internal sealed class EditSession
{
    private sealed record Memento(byte[] Base, IReadOnlyList<EditShape> Shapes, int NextStep);

    private const int MaxUndo = 12;
    private byte[] _base;
    private readonly int _w, _h;
    private readonly List<EditShape> _shapes = new();
    private readonly List<Memento> _undo = new();
    private readonly List<Memento> _redo = new();
    private int _nextStep = 1;

    public EditSession(BitmapSource source)
    {
        _w = source.PixelWidth;
        _h = source.PixelHeight;
        _base = ToBgra(source);
        BaseBitmap = MakeBitmap();
    }

    public BitmapSource BaseBitmap { get; private set; }
    public int Width => _w;
    public int Height => _h;
    public int NextStep => _nextStep;
    public IReadOnlyList<EditShape> Shapes => _shapes;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public event Action? Changed;

    public void Add(EditShape shape)
    {
        Push();
        _shapes.Add(shape);
        if (shape.Kind == EditShapeKind.Step) _nextStep++;
        Changed?.Invoke();
    }

    public void ApplyPixelate(RectPx region, int block) => ApplyPixels(b => EditEffects.Pixelate(b, _w, _h, region, block));

    public void ApplyBlur(RectPx region, int radius) => ApplyPixels(b => EditEffects.Blur(b, _w, _h, region, radius));

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var m = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(new Memento(_base, _shapes.ToList(), _nextStep));
        Restore(m);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var m = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(new Memento(_base, _shapes.ToList(), _nextStep));
        Restore(m);
        Changed?.Invoke();
        return true;
    }

    /// <summary>The composed image: base pixels with every annotation drawn on top, at native resolution.</summary>
    public BitmapSource Flatten()
    {
        var rtb = new RenderTargetBitmap(_w, _h, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(BaseBitmap, new Rect(0, 0, _w, _h));
            AnnotationRenderer.Draw(dc, _shapes);
        }
        rtb.Render(dv);
        return rtb;
    }

    private void ApplyPixels(Action<byte[]> effect)
    {
        Push();
        var next = (byte[])_base.Clone();
        effect(next);
        _base = next;
        BaseBitmap = MakeBitmap();
        Changed?.Invoke();
    }

    private void Push()
    {
        _undo.Add(new Memento(_base, _shapes.ToList(), _nextStep));
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
        _redo.Clear();
    }

    private void Restore(Memento m)
    {
        _base = m.Base;
        _shapes.Clear();
        _shapes.AddRange(m.Shapes);
        _nextStep = m.NextStep;
        BaseBitmap = MakeBitmap();
    }

    private BitmapSource MakeBitmap()
    {
        var bmp = BitmapSource.Create(_w, _h, 96, 96, PixelFormats.Bgra32, null, _base, _w * 4);
        bmp.Freeze();
        return bmp;
    }

    private static byte[] ToBgra(BitmapSource source)
    {
        var converted = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(bytes, converted.PixelWidth * 4, 0);
        return bytes;
    }
}
