using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;

internal static partial class Program
{
    private static void TestStripCut()
    {
        TestStripCutGeometryGuard();
        TestStripCutDocument();
        TestStripCutControls();
        Console.WriteLine("Offscreen strip-cut guard, keyboard controls, export, privacy, and Undo proofs passed.");
    }

    private static void TestStripCutGeometryGuard()
    {
        // The anchors in each case sit before the cut. Thick strokes, text ink, arrowheads,
        // labels and step badges may still overlap its pixels. The side check must use the drawing.
        (EditShape Shape, StripAxis Axis, int First, int Last, string Reason)[] blocked =
        [
            (new(EditShapeKind.Line, 20, 20, 60, 20, "#111111", 10), StripAxis.Rows, 25, 33, "thick line ink"),
            (new(EditShapeKind.Line, 20, 24, 60, 24, "#111111", 2), StripAxis.Rows, 26, 36, "stroke ending exactly at the first strip boundary"),
            (new(EditShapeKind.Line, 20, 32, 60, 32, "#111111", 2), StripAxis.Rows, 25, 31, "stroke starting exactly at the trailing strip boundary"),
            (new(EditShapeKind.Text, 20, 10, 20, 10, "#111111", 8, Text: "Tall label"), StripAxis.Rows, 29, 39, "text glyphs below their anchor"),
            (new(EditShapeKind.Arrow, 38, 10, 38, 23, "#111111", 8), StripAxis.Columns, 43, 51, "arrowhead outside the shaft"),
            (new(EditShapeKind.Callout, 12, 8, 20, 15, "#111111", 2, Text: "Callout"), StripAxis.Columns, 35, 49, "callout box to the right of its label anchor"),
            (new(EditShapeKind.Step, 20, 20, 20, 20, "#111111", 2, Number: 1), StripAxis.Rows, 29, 36, "step badge beyond its center"),
            (new(EditShapeKind.Pen, 20, 14, 22, 18, "#111111", 2, Points: [20, 14, 24, 25, 22, 18]), StripAxis.Rows, 25, 31, "an editable point beyond its stored endpoints"),
        ];
        foreach (var (shape, axis, first, last, reason) in blocked)
        {
            var session = new EditSession(EditorDocument.CreateWhiteboard(120, 100));
            session.Add(shape);
            var bitmap = session.BaseBitmap;
            int depth = session.HistoryDepth;
            bool AnchorOutside(double x, double y)
            {
                double coord = axis == StripAxis.Rows ? y : x;
                return coord < first - 1 || coord >= last;
            }
            Require(AnchorOutside(shape.X1, shape.Y1) && AnchorOutside(shape.X2, shape.Y2),
                $"The {reason} fixture must leave both stored anchors outside the strip.");
            if (!reason.Contains("boundary", StringComparison.Ordinal))
            {
                var flattened = CutBgra(session.Flatten());
                bool hasInk = Enumerable.Range(0, session.Width * session.Height).Any(i =>
                {
                    int position = axis == StripAxis.Rows ? i / session.Width + 1 : i % session.Width + 1;
                    return position >= first && position <= last
                        && (flattened[i * 4] != 255 || flattened[i * 4 + 1] != 255 || flattened[i * 4 + 2] != 255);
                });
                Require(hasInk, $"The {reason} fixture must have actual rendered ink inside the strip.");
            }
            Require(session.ApplyStripCut(axis, first, last) == StripCutResult.TouchesAnnotation
                && ReferenceEquals(bitmap, session.BaseBitmap) && session.Shapes.Single() == shape && session.HistoryDepth == depth,
                $"The cut must refuse {reason} without changing the document or adding Undo.");
        }

        var unsupported = new EditSession(EditorDocument.CreateWhiteboard(120, 100));
        unsupported.Add(new EditShape((EditShapeKind)999, 25, 50, 25, 50, "#111111", 1));
        Require(unsupported.ApplyStripCut(StripAxis.Rows, 3, 5) == StripCutResult.UnsupportedAnnotations
            && unsupported.HistoryDepth == 1 && unsupported.Height == 100,
            "An unrecognized annotation must block a cut instead of guessing its bounds.");
    }

    private static void TestStripCutDocument()
    {
        const int width = 120, height = 100;
        var bytes = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                bytes[i] = (byte)y;
                bytes[i + 1] = (byte)x;
                bytes[i + 2] = 58;
                bytes[i + 3] = 255;
            }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes, width * 4);
        image.Freeze();
        var session = new EditSession(image);
        session.Add(new EditShape(EditShapeKind.Text, 2, 0, 2, 0, "#E5484D", 0.2, Text: "key"));
        Require(session.ApplyRedaction(new RectPx(0, 0, 25, 21)) && session.Shapes.Count == 0, "Could not make the redacted fixture.");
        byte[] black = [0, 0, 0, 255];

        var beforeStrip = new EditShape(EditShapeKind.Line, 30, 10, 90, 13, "#2D9CFF", 2);
        var afterStrip = new EditShape(EditShapeKind.Pen, 42, 69, 80, 75, "#E5484D", 2, Points: [42, 69, 65, 75, 80, 72]);
        var later = new EditShape(EditShapeKind.Step, 86, 88, 86, 88, "#F2CC39", 2, Number: 1);
        session.Add(beforeStrip);
        session.Add(afterStrip);
        session.Add(later);
        var original = session.Snapshot();
        byte[] before = CutBgra(original.Base);
        int depth = session.HistoryDepth;

        Require(session.ApplyStripCut(StripAxis.Rows, 41, 60) == StripCutResult.Applied && session.Width == 120 && session.Height == 80
            && session.HistoryDepth == depth + 1 && session.NextStep == 2 && session.Shapes[0] == beforeStrip
            && session.Shapes[1].Y1 == 49 && session.Shapes[1].Y2 == 55
            && session.Shapes[1].Points!.SequenceEqual(new double[] { 42, 49, 65, 55, 80, 52 })
            && session.Shapes[2].Y1 == 68 && session.Shapes[2].Number == 1,
            "A row cut must shift only the annotation coordinates beyond the strip, with one undo step.");
        byte[] afterRows = ImageStripCut.Remove(before, 120, 100, StripAxis.Rows, 41, 60);
        Require(CutBgra(session.BaseBitmap).SequenceEqual(afterRows) && Pixel(session.BaseBitmap, 2, 2).SequenceEqual(black),
            "The new base must contain only retained source pixels including the earlier redaction.");
        Require(session.ApplyStripCut(StripAxis.Columns, 4, 12) == StripCutResult.Applied && session.Width == 111 && session.Height == 80
            && session.Shapes[0].X1 == 21 && session.Shapes[1].Points![0] == 33
            && session.Shapes[2].X1 == 77 && session.HistoryDepth == depth + 2,
            "A column cut must translate the surviving annotations on its far side.");
        byte[] afterBoth = ImageStripCut.Remove(afterRows, 120, 80, StripAxis.Columns, 4, 12);
        var output = session.Flatten();
        Require(CutBgra(session.BaseBitmap).SequenceEqual(afterBoth) && Pixel(output, 2, 2).SequenceEqual(black),
            "A strip may cross opaque redacted base pixels but cannot expose what was removed by Redact.");
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(output));
        encoder.Save(png);
        png.Position = 0;
        var decoded = new PngBitmapDecoder(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Require(decoded.PixelWidth == 111 && decoded.PixelHeight == 80 && CutBgra(decoded).SequenceEqual(CutBgra(output)),
            "A normal PNG export must encode the smaller composed document.");

        var folder = Directory.CreateTempSubdirectory("snipit-strip-test-");
        string path = Path.Combine(folder.FullName, "cut.snipit");
        try
        {
            EditorDocument.Save(path, session.BaseBitmap, session.Shapes, session.NextStep);
            using (var file = ZipFile.OpenRead(path))
                Require(file.Entries.Select(e => e.FullName).Order().SequenceEqual(new[] { "annotations.json", "image.png" }),
                    "An editable output must not keep any hidden strip, source snapshot or Undo entry.");
            var reopened = EditorDocument.Open(path);
            var reloaded = new EditSession(reopened.Image, shapes: reopened.Shapes, nextStep: reopened.NextStep);
            Require(!reloaded.CanUndo && reloaded.Shapes.Count == 3 && reloaded.Shapes.All(s => s.Text != "key")
                && CutBgra(reloaded.BaseBitmap).SequenceEqual(afterBoth) && CutBgra(reloaded.Flatten()).SequenceEqual(CutBgra(output)),
                "A new editable project must show only the kept pixels, annotations and prior redaction.");
            Require(reloaded.Delete(1) && reloaded.Shapes.Count == 2, "A surviving pen must still be independently editable.");
        }
        finally { File.Delete(path); folder.Delete(); }

        Require(session.Undo() && session.Width == 120 && session.Height == 80 && CutBgra(session.BaseBitmap).SequenceEqual(afterRows)
            && session.Undo() && session.Width == 120 && session.Height == 100 && session.HistoryDepth == depth
            && CutBgra(session.BaseBitmap).SequenceEqual(before) && session.Shapes.SequenceEqual(original.Shapes)
            && Pixel(session.BaseBitmap, 2, 2).SequenceEqual(black), "Undo restores each cut precisely without undoing the older redaction.");
        Require(session.Redo() && session.Redo() && CutBgra(session.Flatten()).SequenceEqual(CutBgra(output)),
            "Redo must produce the same pixels and annotations as the original cut.");
    }

    private static void TestStripCutControls()
    {
        var session = new EditSession(EditorDocument.CreateWhiteboard(120, 100));
        session.Add(new EditShape(EditShapeKind.Line, 20, 20, 60, 20, "#111111", 10));
        var dialog = new StripCutDialog(session.BaseBitmap, session.ApplyStripCut);
        try
        {
            var controls = Descendants(dialog).ToArray();
            var axis = controls.OfType<ComboBox>().Single();
            var first = controls.OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "First row");
            var last = controls.OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "Last row");
            var apply = controls.OfType<Button>().Single(b => b.IsDefault);
            Require(axis.Focusable && first.Focusable && last.Focusable && KeyboardNavigation.GetIsTabStop(first)
                && controls.OfType<Button>().Any(b => b.IsCancel) && !apply.IsEnabled,
                "The actual dialog must expose keyboard controls with names, Enter and cancel.");
            first.Text = "1";
            last.Text = "100";
            Require(!apply.IsEnabled, "The editor must not offer to remove the entire image.");
            first.Text = "25";
            last.Text = "33";
            Require(apply.IsEnabled && controls.OfType<TextBlock>().Any(t => t.Text == "New image: 120 x 91 pixels."),
                "A valid row range must show its proposed dimensions.");
            var preview = controls.OfType<Canvas>().Single();
            var band = preview.Children.OfType<Border>().Single();
            Require(band.Visibility == Visibility.Visible && Math.Abs(Canvas.GetTop(band) - preview.Height * 0.24) < 0.001
                && Math.Abs(band.Height - preview.Height * 0.09) < 0.001, "The preview must mark the same inclusive rows.");
            var before = session.BaseBitmap;
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(dialog.AppliedSize is null && ReferenceEquals(before, session.BaseBitmap) && session.HistoryDepth == 1
                && controls.OfType<TextBlock>().Any(t => t.Text.StartsWith("The strip touches an annotation.", StringComparison.Ordinal)),
                "The dialog must report a blocked cut and retain its inputs, without editing the master.");
            axis.SelectedIndex = 1;
            Require(AutomationProperties.GetName(first) == "First column" && AutomationProperties.GetName(last) == "Last column"
                && controls.OfType<TextBlock>().Any(t => t.Text == "New image: 111 x 100 pixels."),
                "The column choice must update both field labels and result width.");
        }
        finally { dialog.Close(); }

        var cap = new CaptureResult(session.BaseBitmap, new RectPx(0, 0, 120, 100), false, 0, 1);
        var prefs = new Preferences();
        var editor = new EditorWindow(cap, new CaptureMeta("Strip test"), 1, 0, () => prefs, () => { }, (_, _, _) => { });
        try
        {
            var button = Descendants(editor).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Cut strip");
            Require(button.Focusable && KeyboardNavigation.GetIsTabStop(button) &&
                !string.IsNullOrEmpty(AutomationProperties.GetHelpText(button)), "Cut strip must be discoverable in the real editor.");
        }
        finally { editor.Close(); }
    }

    private static byte[] CutBgra(BitmapSource input)
    {
        BitmapSource image = input.Format == PixelFormats.Bgra32 ? input : new FormatConvertedBitmap(input, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(bytes, image.PixelWidth * 4, 0);
        return bytes;
    }
}
