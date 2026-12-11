using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;
using Snipit.Native;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var session = CreateSession();
        var before = session.Flatten();
        var beforeUndoDepth = session.HistoryDepth;
        Require(!session.ApplyRedaction(new RectPx(40, 40, 5, 5)) && session.HistoryDepth == beforeUndoDepth,
            "A box outside the image must not create an undo step.");
        Require(session.ApplyRedaction(new RectPx(-3, -2, 17, 14)), "A box crossing the edge must cover the in-frame pixels.");
        var redacted = session.Flatten();
        Require(session.Shapes.Count == 0, "No old annotation may be moved out of the redaction.");
        Require(Pixel(redacted, 0, 0).SequenceEqual(new byte[] { 0, 0, 0, 255 })
            && Pixel(redacted, 4, 4).SequenceEqual(new byte[] { 0, 0, 0, 255 }), "The base and annotation under the box must be opaque black.");
        Require(Pixel(redacted, 16, 16).SequenceEqual(Pixel(before, 16, 16)), "A pixel outside the selection must not change.");
        Require(session.Undo() && session.Shapes.Count == 1 && Pixel(session.Flatten(), 4, 4).SequenceEqual(Pixel(before, 4, 4)),
            "Undo must restore the exact prior view and editable annotation.");
        Require(session.Redo() && session.Shapes.Count == 0 && Pixel(session.Flatten(), 4, 4).SequenceEqual(Pixel(redacted, 4, 4)),
            "Redo must remove the sensitive pixels and the old editable annotation again.");
        TestProjects(session);
        TestDrawing();
        TestCropAndAdjustments();
        TestScreenRuler();
        Console.WriteLine("Offscreen editor privacy, editable project, drawing, and measurement proofs passed.");
    }

    private static void TestProjects(EditSession redacted)
    {
        var folder = Directory.CreateTempSubdirectory("snipit-project-test-");
        try
        {
            string path = Path.Combine(folder.FullName, "fixture.snipit");
            var original = CreateSession();
            original.Add(new EditShape(EditShapeKind.Step, 20, 14, 20, 14, "#2D9CFF", 6, Number: 1));
            var snapshot = original.Snapshot();
            // The real WPF save action performs the encode on a worker.
            Task.Run(() => EditorDocument.Save(path, snapshot.Base, snapshot.Shapes, original.NextStep)).GetAwaiter().GetResult();
            var saved = EditorDocument.Open(path);
            var loaded = new EditSession(saved.Image, shapes: saved.Shapes, nextStep: saved.NextStep);
            Require(loaded.Shapes.SequenceEqual(original.Shapes) && loaded.NextStep == 2, "Projects must restore editable annotations and numbering.");
            Require(!loaded.CanUndo && Pixel(loaded.Flatten(), 4, 4).SequenceEqual(Pixel(original.Flatten(), 4, 4)),
                "Projects restore the picture, but do not contain undo history.");
            Require(loaded.Delete(0) && loaded.Undo() && loaded.Shapes.Count == 2, "Reopened annotations are editable with new undo history.");

            byte[] originalFile = File.ReadAllBytes(path);
            using (var lockFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bool refused = false;
                try { EditorDocument.Save(path, redacted.BaseBitmap, redacted.Shapes, redacted.NextStep); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { refused = true; }
                Require(refused, "A locked destination must not be overwritten.");
            }
            Require(File.ReadAllBytes(path).SequenceEqual(originalFile) && Directory.GetFiles(folder.FullName).Length == 1,
                "A failed replacement must keep the prior project and remove the temporary file.");

            const string samplePrivateText = "SYNTHETIC_PRIVATE";
            redacted.Add(new EditShape(EditShapeKind.Text, 3, 1, 3, 1, "#FFFFFF", 4, Text: samplePrivateText));
            Require(redacted.ApplyRedaction(new RectPx(0, 0, redacted.Width, redacted.Height))
                && redacted.CanUndo, "A committed redaction can be undone only in the live session.");
            EditorDocument.Save(path, redacted.BaseBitmap, redacted.Shapes, redacted.NextStep);
            var masked = EditorDocument.Open(path);
            var reopened = new EditSession(masked.Image, shapes: masked.Shapes, nextStep: masked.NextStep);
            Require(masked.Shapes.Count == 0 && !reopened.CanUndo && !reopened.Undo(),
                "The reopened project must not contain movable private text or previous image states.");
            var flattened = reopened.Flatten();
            for (int y = 0; y < flattened.PixelHeight; y++)
                for (int x = 0; x < flattened.PixelWidth; x++)
                    Require(Pixel(flattened, x, y).SequenceEqual(new byte[] { 0, 0, 0, 255 }),
                        "Exporting a reopened project may not restore any covered base or annotation pixels.");
            using (var zip = ZipFile.OpenRead(path))
            {
                using var entries = new StreamReader(zip.GetEntry("annotations.json")!.Open());
                var raw = entries.ReadToEnd();
                Require(zip.Entries.Count == 2 && !raw.Contains(samplePrivateText, StringComparison.OrdinalIgnoreCase)
                    && !raw.Contains("history", StringComparison.OrdinalIgnoreCase),
                    "The project archive must not serialize hidden original data or undo history.");
            }
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                zip.GetEntry("annotations.json")!.Delete();
                using var newer = new StreamWriter(zip.CreateEntry("annotations.json").Open());
                newer.Write("""{"Version":999,"Shapes":[],"NextStep":1}""");
            }
            bool unsupported = false;
            try { EditorDocument.Open(path); }
            catch (InvalidDataException ex) when (ex.Message.Contains("version", StringComparison.OrdinalIgnoreCase)) { unsupported = true; }
            Require(unsupported, "An unsupported project version must fail before loading the pixels.");
        }
        finally
        {
            foreach (var file in folder.EnumerateFiles()) file.Delete();
            folder.Delete();
        }
    }

    private static void TestCropAndAdjustments()
    {
        var session = CreateSession();
        var original = session.Flatten();
        Require(!session.ApplyCrop(new RectPx(0, 0, 24, 24)) && session.Shapes.Count == 1,
            "Cropping to the full image must preserve existing annotations.");
        Require(session.ApplyCrop(new RectPx(-2, 3, 18, 12)) && session.Width == 16 && session.Height == 12,
            "Crop must select only the intersection with the image.");
        Require(Pixel(session.Flatten(), 4, 1).SequenceEqual(Pixel(original, 4, 4)) && session.Shapes.Count == 0,
            "Crop must keep the exact composited pixels at the selected coordinates.");
        Require(session.Undo() && session.Width == 24 && session.Height == 24 && session.Shapes.Count == 1,
            "Undo must restore dimensions, base pixels and editable annotations.");
        Require(session.Redo() && session.Width == 16 && session.Height == 12 && session.Shapes.Count == 0,
            "Redo must restore the crop and its own dimensions.");

        var cropped = session.Flatten();
        session.ApplyImageTransform(image => new TransformedBitmap(image, new RotateTransform(90)));
        Require(session.Width == 12 && session.Height == 16, "Rotate right must swap cropped dimensions.");
        var rotated = session.Flatten();
        Require(Pixel(rotated, 10, 4).SequenceEqual(Pixel(cropped, 4, 1)), "Rotate right must move the selected pixel exactly.");
        session.ApplyImageTransform(image => new TransformedBitmap(image, new ScaleTransform(-1, 1)));
        Require(Pixel(session.Flatten(), 1, 4).SequenceEqual(Pixel(rotated, 10, 4)), "Horizontal flip must mirror the rotated version.");
        session.ApplyColorTransform(PixelAdjust.Grayscale);
        var gray = Pixel(session.Flatten(), 0, 0);
        Require(gray[0] == gray[1] && gray[1] == gray[2] && gray[3] == 255, "Grayscale must preserve alpha.");
        Require(session.Undo() && Pixel(session.Flatten(), 1, 4).SequenceEqual(Pixel(rotated, 10, 4)),
            "Undo after an adjustment must restore its immediate predecessor.");
    }

    private static void TestDrawing()
    {
        var session = CreateSession();
        var initial = session.Flatten();
        var stroke = new EditShape(EditShapeKind.Pen, 1, 1, 12, 15, "#FFFFFF", 3, Points: [1, 1, 5, 9, 12, 15]);
        session.Add(stroke);
        Require(!Pixel(session.Flatten(), 5, 9).SequenceEqual(Pixel(initial, 5, 9)), "The pen must render its intermediate points.");
        var moved = ShapeTransform.Move(stroke, 2, 3);
        Require(moved.Points!.SequenceEqual(new double[] { 3, 4, 7, 12, 14, 18 }), "Moving a pen stroke must move each point.");
        var resized = ShapeTransform.Resize(stroke, HandleGrip.BottomRight, 23, 22);
        Require(resized.Points![0] == 1 && resized.Points[1] == 1 && resized.Points[^2] == 23 && resized.Points[^1] == 22,
            "Resizing a pen stroke must scale the path, not just the selection box.");

        var marker = new EditShape(EditShapeKind.Highlight, 1, 12, 8, 19, "#F2CC39", 4);
        session.Add(marker);
        var highlighted = Pixel(session.Flatten(), 2, 17);
        Require(!highlighted.SequenceEqual(Pixel(initial, 2, 17)) && !highlighted.SequenceEqual(new byte[] { 0x39, 0xCC, 0xF2, 255 }),
            "A highlight must appear without hiding the base pixels.");

        var callout = new EditShape(EditShapeKind.Callout, 9, 2, 20, 18, "#FFFFFF", 2, Text: "Note");
        Require(ShapeTransform.GripAt(callout, 9, 2, 2) == HandleGrip.Start && ShapeTransform.GripAt(callout, 20, 18, 2) == HandleGrip.End,
            "Both visible callout endpoints must be selectable.");
        var adjusted = ShapeTransform.Resize(callout, HandleGrip.End, 18, 20);
        Require(adjusted.X1 == 9 && adjusted.Y1 == 2 && adjusted.X2 == 18 && adjusted.Y2 == 20 && adjusted.Text == "Note",
            "Moving the label must keep the callout's target.");
        session.Add(adjusted);
        Require(!Pixel(session.Flatten(), 22, 23).SequenceEqual(Pixel(initial, 22, 23)),
            "The edited label must appear in the image.");
        Require(session.Undo() && session.Shapes.Count == 3 && session.Redo() && session.Shapes.Count == 4,
            "Restored drawing tools must use the common undo and redo stack.");
    }

    private static void TestScreenRuler()
    {
        // Replay the same handlers a normal pointer uses, without opening windows or
        // using the OS injection path (the real hook deliberately refuses injected input).
        var display = MonitorEnumerator.Refresh(log: false).FirstOrDefault();
        Require(display is not null && display.Bounds.Width > 100 && display.Bounds.Height > 100,
            "A Windows display with a known physical rectangle is required.");
        var box = display!.Bounds;
        var prefs = new Preferences();
        using var overlays = new OverlayHost([], OverlayStyle.From(prefs, false));
        using var hook = new InputHook();
        using var uia = new UiaWorker();
        var picker = new RegionPicker(new PickerContext
            { Hook = hook, Overlays = overlays, Prefs = prefs, Uia = uia }, captureOnRelease: false, measureOnly: true);
        var run = picker.RunAsync(CancellationToken.None);
        Require(hook.KeyDown!(0x46) && !run.IsCompleted, "F must not switch from measurement to a full-screen capture.");
        hook.LeftDown!(box.X + 12, box.Y + 16);
        hook.Move!(box.X + 74, box.Y + 58);
        hook.LeftUp!(box.X + 74, box.Y + 58);
        Require(!run.IsCompleted, "Release must not capture the screen or close the ruler.");
        hook.KeyDown!(0x0D);
        var result = run.GetAwaiter().GetResult();
        Require(result.Kind == PickKind.Picked && result.Result?.Rect == new RectPx(box.X + 12, box.Y + 16, 62, 42),
            "The ruler must return the exact physical rectangle, independent of scale.");
        Require(hook.LeftDown is null && hook.KeyDown is null, "Finish must remove picker handlers.");

        var cancelled = picker.RunAsync(CancellationToken.None);
        hook.KeyDown!(0x1B);
        Require(cancelled.GetAwaiter().GetResult().Kind == PickKind.Cancel && hook.LeftDown is null,
            "Escape must remove the ruler without producing a rectangle.");
    }

    private static EditSession CreateSession()
    {
        const int side = 24;
        byte[] input = new byte[side * side * 4];
        for (int i = 0; i < input.Length; i += 4)
        {
            input[i] = 29;
            input[i + 1] = 58;
            input[i + 2] = 96;
            input[i + 3] = 255;
        }
        var image = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, input, side * 4);
        image.Freeze();
        var session = new EditSession(image);
        session.Add(new EditShape(EditShapeKind.Rectangle, 4, 4, 20, 20, "#E5484D", 2));
        return session;
    }

    private static byte[] Pixel(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel;
    }

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
}
