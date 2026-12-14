using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// One open capture in the editor: the base pixels plus the annotation list. Every
/// committed change pushes an undo memento; pixel effects are baked into the base through
/// <see cref="EditEffects"/>, annotations stay vector until save or copy flattens the two
/// together.
/// </summary>
/// <remarks>
/// The undo history is a real memory budget: each memento is charged for the bytes it holds
/// (a full copy of the base image for pixel effects, the shape list for annotation edits),
/// a shared array is only charged once, and the history goes into a
/// <see cref="UndoBudget{T}"/> that evicts the oldest states once the total passes the
/// ceiling. The newest state is always kept, so the last edit is never lost.
/// </remarks>
internal sealed partial class EditSession
{
    private sealed record Memento(byte[] Base, IReadOnlyList<EditShape> Shapes, int Width, int Height, int NextStep, long Bytes);

    /// <summary>Ceiling for the whole history; the README's 512 MB, now enforced rather than estimated.</summary>
    public const long HistoryBudgetBytes = UndoBudget<Memento>.DefaultBytes;

    private byte[] _base;
    private int _w, _h;
    private readonly List<EditShape> _shapes = new();
    private readonly UndoBudget<Memento> _history;
    /// <summary>Reference counts of the base arrays the history holds, so shared pixels are charged once.</summary>
    private readonly Dictionary<byte[], int> _heldPixels = new(ReferenceEqualityComparer.Instance);
    private int _nextStep = 1;

    public EditSession(BitmapSource source, long historyBudgetBytes = HistoryBudgetBytes,
        IReadOnlyList<EditShape>? shapes = null, int nextStep = 1)
    {
        _w = source.PixelWidth;
        _h = source.PixelHeight;
        _base = ToBgra(source);
        if (shapes is not null) _shapes.AddRange(shapes);
        _nextStep = nextStep;
        BaseBitmap = MakeBitmap();
        _history = new UndoBudget<Memento>(historyBudgetBytes)
        {
            Weigh = m => Math.Max(0, m.Bytes),
            Evicted = m => Release(m.Base),
        };
    }

    public BitmapSource BaseBitmap { get; private set; }
    public int Width => _w;
    public int Height => _h;
    public int NextStep => _nextStep;
    public IReadOnlyList<EditShape> Shapes => _shapes;
    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    /// <summary>Bytes the undo and redo states currently hold (for the status line and tests).</summary>
    public long HistoryBytes => _history.TotalBytes;

    /// <summary>How many undo steps are still available (the byte budget, not a fixed count, decides).</summary>
    public int HistoryDepth => _history.UndoCount;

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

    /// <summary>Changes the colour of one shape only. A missing shape or the same colour makes no edit.</summary>
    public bool Recolor(int index, string hex)
    {
        if (index < 0 || index >= _shapes.Count || string.Equals(_shapes[index].Color, hex, StringComparison.OrdinalIgnoreCase)) return false;
        Replace(index, _shapes[index] with { Color = hex });
        return true;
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
        if (!changed) _history.DropNewestUndo();
        Changed?.Invoke();
    }

    public void ApplyPixelate(RectPx region, int block) => ApplyPixels(b => EditEffects.Pixelate(b, _w, _h, region, block));

    public void ApplyBlur(RectPx region, int radius) => ApplyPixels(b => EditEffects.Blur(b, _w, _h, region, radius));

    public bool ApplyFill(int x, int y, Color color)
    {
        var next = ContiguousFill.Create(_base, _w, _h, x, y, color.R, color.G, color.B);
        if (next is null) return false;

        // Replace only the base. The annotation list remains editable, and an earlier
        // redaction has already destroyed the original pixels in this version of the base.
        Push();
        _base = next;
        BaseBitmap = MakeBitmap();
        Changed?.Invoke();
        return true;
    }

    public bool ApplyRedaction(RectPx region)
    {
        region = region.Intersect(new RectPx(0, 0, _w, _h));
        if (region.IsEmpty) return false;
        // Cover what the editor actually shows, including annotations. Retaining the previous
        // vectors in a saved project would let a recipient move sensitive text out of the box.
        byte[] next = _shapes.Count == 0 ? (byte[])_base.Clone() : ToBgra(Flatten());
        Redaction.FillRectangles(next, _w, _h, [region]);
        Push();
        _base = next;
        _shapes.Clear();
        BaseBitmap = MakeBitmap();
        Changed?.Invoke();
        return true;
    }

    public bool ApplyCanvasResize(int width, int height)
    {
        if (!CanvasResize.Supports(width, height) || (width == _w && height == _h)) return false;

        double scaleX = (double)width / _w, scaleY = (double)height / _h;
        var shapes = _shapes.Select(shape => CanvasResize.Relocate(shape, scaleX, scaleY)).ToArray();
        // Check the result before committing anything: an unusual off-canvas position may no
        // longer fit the project's valid range after an extreme change in aspect ratio.
        EditorDocument.ValidateResizeAnnotations(shapes, _nextStep, width, height);
        var next = ToBgra(CanvasResize.RenderBase(BaseBitmap, width, height));
        var resized = MakeBitmap(next, width, height);

        Push();
        _base = next;
        _w = width;
        _h = height;
        _shapes.Clear();
        _shapes.AddRange(shapes);
        BaseBitmap = resized;
        Changed?.Invoke();
        return true;
    }

    public bool ApplyCrop(RectPx region)
    {
        region = region.Intersect(new RectPx(0, 0, _w, _h));
        if (region.IsEmpty || region.Width == _w && region.Height == _h) return false;
        ApplyImageTransform(image => new CroppedBitmap(image,
            new Int32Rect(region.X, region.Y, region.Width, region.Height)));
        return true;
    }

    /// <summary>Transforms the image the user sees, with editable annotations restored by Undo.</summary>
    public void ApplyImageTransform(Func<BitmapSource, BitmapSource> transform)
    {
        var image = transform(_shapes.Count == 0 ? BaseBitmap : Flatten());
        var next = ToBgra(image);
        Push();
        _base = next;
        _w = image.PixelWidth;
        _h = image.PixelHeight;
        _shapes.Clear();
        BaseBitmap = MakeBitmap();
        Changed?.Invoke();
    }

    public void ApplyColorTransform(Action<byte[]> transform)
    {
        ApplyImageTransform(image =>
        {
            var pixels = ToBgra(image);
            transform(pixels);
            return BitmapSource.Create(_w, _h, 96, 96, PixelFormats.Bgra32, null, pixels, _w * 4);
        });
    }

    public bool Undo()
    {
        if (!_history.TryUndo(CurrentMemento, out var m)) return false;
        Restore(m);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!_history.TryRedo(CurrentMemento, out var m)) return false;
        Restore(m);
        Changed?.Invoke();
        return true;
    }

    private Memento CurrentMemento() => new(_base, _shapes.ToList(), _w, _h, _nextStep, MementoBytes(_base, _shapes));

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
        // A memento holds its base array by reference. Several mementos usually share one array
        // (annotation edits do not copy pixels), so each array is charged to the history once,
        // the first time it appears, and released when the last memento holding it is evicted.
        var memento = new Memento(_base, _shapes.ToList(), _w, _h, _nextStep, MementoBytes(_base, _shapes));
        _history.Push(memento, memento.Bytes);
    }

    /// <summary>The byte charge for one memento: the shape list, plus the pixels if this array is new to the history.</summary>
    private long MementoBytes(byte[] basePixels, List<EditShape> shapes)
    {
        long cost = Held(basePixels) ? 0 : basePixels.Length;
        foreach (var s in shapes) cost += ShapeBytes(s);
        return cost;
    }

    /// <summary>
    /// Marks a base array as referenced by one more history state, returning whether it was
    /// already tracked (its pixels were therefore already paid for).
    /// </summary>
    private bool Held(byte[] pixels)
    {
        if (_heldPixels.TryGetValue(pixels, out int count)) { _heldPixels[pixels] = count + 1; return true; }
        _heldPixels[pixels] = 1;
        return false;
    }

    /// <summary>One fewer history state refers to an array; the last one out releases it.</summary>
    private void Release(byte[] pixels)
    {
        if (!_heldPixels.TryGetValue(pixels, out int count)) return;
        if (count <= 1) _heldPixels.Remove(pixels);
        else _heldPixels[pixels] = count - 1;
    }

    /// <summary>A rough but stable size for one annotation, so a text edit's history is not free.</summary>
    private static long ShapeBytes(EditShape s) =>
        96 + (s.Points?.Length ?? 0) * sizeof(double) + 2L * ((s.Text?.Length ?? 0) + (s.Color?.Length ?? 0));

    private void Restore(Memento m)
    {
        _base = m.Base;
        _w = m.Width;
        _h = m.Height;
        _shapes.Clear();
        _shapes.AddRange(m.Shapes);
        _nextStep = m.NextStep;
        BaseBitmap = MakeBitmap();
    }

    private BitmapSource MakeBitmap() => MakeBitmap(_base, _w, _h);

    private static BitmapSource MakeBitmap(byte[] pixels, int width, int height)
    {
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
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
