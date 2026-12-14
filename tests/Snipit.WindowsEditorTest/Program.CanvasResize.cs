using System.IO;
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
    private static void TestCanvasResize()
    {
        TestCanvasResizePlan();
        TestCanvasResizeDocument();
        TestCanvasResizeControls();
        Console.WriteLine("Offscreen in-place resize dimensions, geometry, keyboard controls, exports, redaction, and Undo proofs passed.");
    }

    private static void TestCanvasResizePlan()
    {
        Require(CanvasResize.Supports(3840, 2160) && CanvasResize.Supports(1, 16384)
            && !CanvasResize.Supports(16384, 16384) && !CanvasResize.Supports(1, 16385)
            && !CanvasResize.Supports(0, 200) && !CanvasResize.Supports(int.MaxValue, int.MaxValue),
            "Resize must check both sides and total pixel count.");
        Require(CanvasResize.ProportionalSide(401, 201, 101) == 51
            && CanvasResize.ProportionalSide(600, 1, 1) == 1
            && CanvasResize.ProportionalSide(200, 401, 101) == 203,
            "Proportional resize must round and keep at least one pixel.");

        var session = new EditSession(EditorDocument.CreateWhiteboard(160, 100));
        var outside = new EditShape(EditShapeKind.Line, 1500, 31, 1600, 38, "#2D9CFF", 4);
        session.Add(outside);
        var before = session.BaseBitmap;
        int depth = session.HistoryDepth;
        Require(!session.ApplyCanvasResize(160, 100) && !session.ApplyCanvasResize(16_000, 16_000),
            "Unchanged and excessive output sizes must not edit the image.");
        bool rejected = false;
        try { session.ApplyCanvasResize(1000, 1); }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected && session.HistoryDepth == depth && ReferenceEquals(before, session.BaseBitmap)
            && session.Shapes.Single() == outside, "Reject an unsavable annotation geometry before committing any edit.");
    }

    private static void TestCanvasResizeDocument()
    {
        var session = new EditSession(EditorDocument.CreateWhiteboard(160, 100));
        session.Add(new EditShape(EditShapeKind.Text, 4, 4, 4, 4, "#E5484D", 2, Text: "key"));
        Require(session.ApplyRedaction(new RectPx(0, 0, 56, 38)) && session.Shapes.Count == 0,
            "The privacy fixture must bake the redaction and remove old annotation text.");

        var shapes = new[]
        {
            new EditShape(EditShapeKind.Line, 66, 78, 150, 78, "#2D9CFF", 4),
            new EditShape(EditShapeKind.Arrow, 140, 51, 82, 42, "#111111", 3),
            new EditShape(EditShapeKind.Rectangle, 60, 4, 82, 29, "#111111", 2),
            new EditShape(EditShapeKind.Ellipse, 90, 6, 124, 27, "#111111", 2),
            new EditShape(EditShapeKind.Highlight, 125, 9, 147, 24, "#F2CC39", 4),
            new EditShape(EditShapeKind.Pen, 62, 30, 74, 34, "#46A758", 2, Points: [62, 30, 68, 34, 74, 32]),
            new EditShape(EditShapeKind.Text, 60, 96, 60, 96, "#111111", 1, Text: "label"),
            new EditShape(EditShapeKind.Callout, 131, 20, 133, 31, "#111111", 1, Text: "pin"),
            new EditShape(EditShapeKind.Step, 146, 50, 146, 50, "#111111", 1, Number: 1),
        };
        foreach (var shape in shapes) session.Add(shape);
        var before = session.Snapshot();
        var oldBytes = BgraBytes(before.Base);
        int depth = session.HistoryDepth, nextStep = session.NextStep;

        // Unequal axes exercise independently resized images. Integer factors let this fixture
        // check exact geometry rather than testing an approximation of its own expected values.
        Require(session.ApplyCanvasResize(320, 300) && session.Width == 320 && session.Height == 300
            && session.HistoryDepth == depth + 1 && session.NextStep == nextStep
            && session.Shapes.Count == shapes.Length, "Resize must change the same document in one undo step.");
        for (int i = 0; i < shapes.Length; i++)
        {
            var a = shapes[i];
            var b = session.Shapes[i];
            Require(b with { X1 = a.X1, Y1 = a.Y1, X2 = a.X2, Y2 = a.Y2, Points = a.Points } == a
                && b.X1 == a.X1 * 2 && b.Y1 == a.Y1 * 3 && b.X2 == a.X2 * 2 && b.Y2 == a.Y2 * 3,
                $"Resize must align {a.Kind} geometry without replacing its content or style.");
        }
        Require(session.Shapes[5].Points!.SequenceEqual(new double[] { 124, 90, 136, 102, 148, 96 })
            && shapes[5].Points!.SequenceEqual(new double[] { 62, 30, 68, 34, 74, 32 }),
            "Pen points must move without modifying the undo snapshot.");

        byte[] black = [0, 0, 0, 255];
        byte[] white = [255, 255, 255, 255];
        byte[] blue = [255, 0x9C, 0x2D, 255];
        var flattened = session.Flatten();
        Require(Pixel(flattened, 16, 16).SequenceEqual(black) && Pixel(flattened, 314, 292).SequenceEqual(white)
            && Pixel(flattened, 194, 234).SequenceEqual(blue),
            "The exported view must show the redaction, unaffected background and the relocated editable line.");
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(flattened));
        encoder.Save(stream);
        stream.Position = 0;
        var decoded = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Require(decoded.PixelWidth == 320 && decoded.PixelHeight == 300
            && BgraBytes(decoded).SequenceEqual(BgraBytes(flattened)),
            "The normal PNG flatten path must encode exactly the resized view.");

        var folder = Directory.CreateTempSubdirectory("snipit-resize-test-");
        string path = Path.Combine(folder.FullName, "resized.snipit");
        try
        {
            EditorDocument.Save(path, session.BaseBitmap, session.Shapes, session.NextStep);
            var reopened = EditorDocument.Open(path);
            var project = new EditSession(reopened.Image, shapes: reopened.Shapes, nextStep: reopened.NextStep);
            Require(BgraBytes(project.Flatten()).SequenceEqual(BgraBytes(flattened)) && project.Shapes.Count == shapes.Length
                && project.Shapes.All(s => s.Text != "key")
                && Pixel(project.BaseBitmap, 16, 16).SequenceEqual(black), "A reopened editable project must keep the resized geometry and not leak redacted text.");
            Require(project.Delete(0) && Pixel(project.Flatten(), 194, 234).SequenceEqual(white),
                "The relocated line must still be individually editable after opening the project.");
        }
        finally { File.Delete(path); folder.Delete(); }

        Require(session.Undo() && session.Width == 160 && session.Height == 100 && session.HistoryDepth == depth
            && session.Shapes.SequenceEqual(before.Shapes) && session.NextStep == nextStep
            && BgraBytes(session.BaseBitmap).SequenceEqual(oldBytes) && Pixel(session.BaseBitmap, 8, 8).SequenceEqual(black),
            "Undo must restore the exact original document plus its earlier redaction.");
        Require(session.Redo() && session.Width == 320 && session.Height == 300
            && BgraBytes(session.Flatten()).SequenceEqual(BgraBytes(flattened)), "Redo must restore the identical resized document.");
        Require(session.ApplyCanvasResize(160, 150) && session.Shapes[0].Y1 == 117
            && Pixel(session.Flatten(), 8, 8).SequenceEqual(black)
            && session.Undo() && BgraBytes(session.Flatten()).SequenceEqual(BgraBytes(flattened)),
            "Shrinking the resized document must also keep annotation alignment and redact the same area.");
    }

    private static void TestCanvasResizeControls()
    {
        var dialog = new CanvasResizeDialog(160, 100);
        try
        {
            var controls = Descendants(dialog).ToArray();
            var width = controls.OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "Width in pixels");
            var height = controls.OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "Height in pixels");
            var keep = controls.OfType<CheckBox>().Single();
            var apply = controls.OfType<Button>().Single(b => b.IsDefault);
            Require(width.Focusable && height.Focusable && keep.Focusable && KeyboardNavigation.GetIsTabStop(width)
                && controls.OfType<Button>().Any(b => b.IsCancel) && !apply.IsEnabled,
                "Resize options need distinct keyboard-focusable inputs, Enter/Cancel, and an unchanged guard.");
            dialog.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var expectedForeground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground;
            Require(controls.OfType<Label>().Count(l => ReferenceEquals(l.Foreground, expectedForeground)) == 2,
                "Both size labels must keep the current theme's readable foreground.");
            width.Text = "80";
            Require(height.Text == "50" && apply.IsEnabled, "Editing width must update height when the lock is on.");
            height.Text = "51";
            Require(width.Text == "82" && apply.IsEnabled, "Editing height must update width when the lock is on.");
            keep.IsChecked = false;
            width.Text = "16000";
            height.Text = "16000";
            Require(!apply.IsEnabled, "Two individually valid dimensions must not bypass the pixel limit.");
            width.Text = "-1";
            height.Text = "40";
            Require(!apply.IsEnabled, "Invalid input must keep Resize disabled.");
            width.Text = "80";
            Require(apply.IsEnabled && height.Text == "40" && dialog.ChosenSize is null,
                "Unlock permits independent dimensions. Typing alone must not commit a size.");
        }
        finally { dialog.Close(); }

        var source = EditorDocument.CreateWhiteboard(160, 100);
        var result = new CaptureResult(source, new RectPx(0, 0, 160, 100), false, 0, 1);
        var preferences = new Preferences();
        var editor = new EditorWindow(result, new CaptureMeta("Resize test"), 1, 0, () => preferences,
            () => { }, (_, _, _) => { });
        try
        {
            var adjust = Descendants(editor).OfType<Button>().Single(b => Equals(b.Content, "Adjust"));
            var ids = adjust.ContextMenu.Items.OfType<MenuItem>().Select(i => AutomationProperties.GetAutomationId(i)).ToArray();
            Require(adjust.Focusable && KeyboardNavigation.GetIsTabStop(adjust) && ids.Contains("ResizeImage") && ids.Contains("SaveSmallerCopy"),
                "The actual keyboard-reachable Adjust menu must offer separate Resize and Save smaller copy actions.");
        }
        finally { editor.Close(); }
    }

    private static byte[] BgraBytes(BitmapSource input)
    {
        BitmapSource image = input.Format == PixelFormats.Bgra32 ? input : new FormatConvertedBitmap(input, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(bytes, image.PixelWidth * 4, 0);
        return bytes;
    }
}
