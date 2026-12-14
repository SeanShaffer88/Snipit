using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;

internal static partial class Program
{
    private static void TestFillSession()
    {
        var session = CreateSession();
        Require(session.ApplyRedaction(new RectPx(2, 2, 6, 6)), "Could not create a redacted fixture.");
        var annotation = new EditShape(EditShapeKind.Line, 15, 14, 22, 20, "#E5484D", 2);
        session.Add(annotation);
        byte[] protectedPixel = [0, 0, 0, 255];
        byte[] fillPixel = [255, 255, 0, 255];
        byte[] unrelatedPixel = Pixel(session.BaseBitmap, 23, 23);
        int depth = session.HistoryDepth;

        Require(session.ApplyFill(3, 3, Colors.Aqua), "Fill must work on the existing (already opaque) redaction pixels.");
        Require(session.HistoryDepth == depth + 1 && session.Shapes.SequenceEqual([annotation])
            && Pixel(session.BaseBitmap, 3, 3).SequenceEqual(fillPixel)
            && Pixel(session.BaseBitmap, 23, 23).SequenceEqual(unrelatedPixel),
            "Fill must add one Undo and change only the selected base region, not the annotation list.");
        Require(!session.ApplyFill(3, 3, Colors.Aqua) && session.HistoryDepth == depth + 1,
            "A same-color fill must not add another Undo step.");
        Require(session.Undo() && session.HistoryDepth == depth && session.Shapes.SequenceEqual([annotation])
            && Pixel(session.BaseBitmap, 3, 3).SequenceEqual(protectedPixel),
            "Undo of Fill must recover the redacted state, not the pre-redaction content.");
        Require(session.Redo() && session.Shapes.SequenceEqual([annotation])
            && Pixel(session.BaseBitmap, 3, 3).SequenceEqual(fillPixel),
            "Redo must reapply only the opaque fill.");
    }

    private static void TestFillToolbarAndKeyboard()
    {
        var fixture = CreateSession();
        var rect = new RectPx(0, 0, fixture.Width, fixture.Height);
        int stride = rect.Width * 4;
        var pixels = new byte[stride * rect.Height];
        fixture.BaseBitmap.CopyPixels(pixels, stride, 0);
        pixels[0] = 123; // Top-left pixel is its own component.
        var input = BitmapSource.Create(rect.Width, rect.Height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        input.Freeze();
        var result = new CaptureResult(input, rect, false, 0, 1);
        var editor = new EditorWindow(result, new CaptureMeta("Fill test"), 1, 0, () => new Preferences(),
            () => { }, (_, _, _) => { });
        try
        {
            // EnsureHandle creates a hidden source. No app host, capture or global input is used.
            var source = HwndSource.FromHwnd(new WindowInteropHelper(editor).EnsureHandle())!;
            editor.Measure(new Size(editor.Width, editor.Height));
            editor.Arrange(new Rect(0, 0, editor.Width, editor.Height));
            editor.UpdateLayout();
            var descendants = Descendants(editor).ToArray();
            var fill = descendants.OfType<Button>().Single(b => Equals(b.Content, "Fill"));
            var canvas = descendants.OfType<AnnotationCanvas>().Single();
            var image = descendants.OfType<Image>().Single(x => x.Source is BitmapSource);
            Require(fill.Focusable && KeyboardNavigation.GetIsTabStop(fill) &&
                fill.ToolTip is string tip && tip.Contains("Enter", StringComparison.Ordinal),
                "The Fill tool must have keyboard focus and visible instructions.");

            fill.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Press(Key key) => canvas.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });

            for (int i = 0; i < fixture.Width; i++) Press(Key.Right);
            for (int i = 0; i < fixture.Height; i++) Press(Key.Down);
            for (int i = 0; i < fixture.Width; i++) Press(Key.Left);
            for (int i = 0; i < fixture.Height; i++) Press(Key.Up);
            Press(Key.Enter);
            Require(image.Source is BitmapSource filled
                && Pixel(filled, 0, 0).SequenceEqual(new byte[] { 0x4D, 0x48, 0xE5, 255 })
                && Pixel(filled, 1, 0).SequenceEqual(Pixel(input, 1, 0)),
                "The real Fill button and canvas keyboard events must fill only the distinct top-left pixel.");
            Press(Key.Escape);
            var undo = descendants.OfType<Button>().Single(b =>
                b.ToolTip is string help && help.StartsWith("Undo the last edit.", StringComparison.Ordinal));
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(image.Source is BitmapSource undone && Pixel(undone, 0, 0).SequenceEqual(Pixel(input, 0, 0)),
                "The editor Undo button must restore the fill across its full area.");
        }
        finally { editor.Close(); }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return item;
            foreach (var child in Descendants(item)) yield return child;
        }
    }
}
