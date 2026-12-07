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
    // Count alone is not a bound: each pixel effect keeps a full copy of the base image, so
    // twelve mementos of a 4K capture would hold ~400 MB. The stack is also capped by bytes
    // (mementos that share one base array count once).
    private const long MaxUndoBytes = 192L * 1024 * 1024;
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

    /// <summary>Raised when the base pixels or the shape list changed: the view rebuilds from <see cref="Snapshot"/>.</summary>
    public event Action? Changed;

    /// <summary>
    /// An immutable view for the composition step: the frozen base bitmap and a copy of the
    /// shape list, safe to hand to a worker thread while the user keeps editing.
    /// </summary>
    public (BitmapSource Base, IReadOnlyList<EditShape> Shapes, int Width, int Height) Snapshot() =>
        (BaseBitmap, _shapes.ToArray(), _w, _h);

    /// <summary>
    /// Raised when only the shape list changed (a move, a resize, a delete). The window redraws
    /// the overlay without rebuilding the base bitmap, which is what keeps dragging smooth.
    /// </summary>
    public event Action? ShapesChanged;

    public void Add(EditShape shape)
    {
        Push();
        _shapes.Add(shape);
        if (shape.Kind == EditShapeKind.Step) _nextStep++;
        Changed?.Invoke();
    }

    /// <summary>
    /// Replaces one shape in place, as one undo step. Moving and resizing call this on every
    /// pointer step; the caller decides where a drag becomes an undo entry (see
    /// <see cref="BeginGesture"/> and <see cref="CommitGesture"/>).
    /// </summary>
    public void Replace(int index, EditShape shape, bool recordUndo = true)
    {
        if (index < 0 || index >= _shapes.Count) return;
        if (recordUndo) Push();
        _shapes[index] = shape;
        if (recordUndo) Changed?.Invoke(); else ShapesChanged?.Invoke();
    }

    /// <summary>Removes a shape; returns false when the index is not a shape.</summary>
    public bool Delete(int index)
    {
        if (index < 0 || index >= _shapes.Count) return false;
        Push();
        _shapes.RemoveAt(index);
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Opens one undo step for a gesture that follows: the snapshot is taken now, and the
    /// gesture's live updates are not recorded separately (see <see cref="LiveReplace"/>).
    /// </summary>
    public void BeginGesture() => Push();

    /// <summary>Applies a gesture update without adding an undo step of its own.</summary>
    public void LiveReplace(int index, EditShape shape)
    {
        if (index < 0 || index >= _shapes.Count) return;
        _shapes[index] = shape;
        ShapesChanged?.Invoke();
    }

    /// <summary>
    /// Ends a gesture: keeps the step opened by <see cref="BeginGesture"/> when anything
    /// changed, and drops it (restoring the redo stack) when the gesture was a no-op click.
    /// </summary>
    public void CommitGesture(bool changed)
    {
        // Push() cleared the redo stack when the gesture opened, so a committed drag leaves the
        // redo stack empty and an undone drag cannot be redone into a half-open gesture.
        if (!changed && _undo.Count > 0)
        {
            _undo.RemoveAt(_undo.Count - 1);
            _redo.Clear();
        }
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
        Trim(_redo);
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
        Trim(_undo);
        Restore(m);
        Changed?.Invoke();
        return true;
    }

    /// <summary>The composed image: base pixels with every annotation drawn on top, at native resolution.</summary>
    public BitmapSource Flatten() => Compose(BaseBitmap, _shapes, _w, _h);

    /// <summary>
    /// The one flattening path, shared by save, copy, pin and the background export. Pure with
    /// respect to the session (frozen bitmap in, frozen bitmap out), so a caller can run it on
    /// a worker thread while the user keeps editing.
    /// </summary>
    public static BitmapSource Compose(BitmapSource baseImage, IReadOnlyList<EditShape> shapes, int width, int height)
    {
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(baseImage, new Rect(0, 0, width, height));
            AnnotationRenderer.Draw(dc, shapes);
        }
        rtb.Render(dv);
        rtb.Freeze();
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
        Trim(_undo);
        _redo.Clear();
    }

    /// <summary>Drops the oldest mementos beyond the count cap, then beyond the byte cap (keeping at least one).</summary>
    private static void Trim(List<Memento> stack)
    {
        while (stack.Count > MaxUndo) stack.RemoveAt(0);
        while (stack.Count > 1 && HeldBytes(stack) > MaxUndoBytes) stack.RemoveAt(0);
    }

    /// <summary>Bytes held by the pixel snapshots in a stack; snapshots sharing one array count once.</summary>
    private static long HeldBytes(List<Memento> stack)
    {
        var seen = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        long total = 0;
        foreach (var m in stack)
            if (seen.Add(m.Base)) total += m.Base.Length;
        return total;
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
