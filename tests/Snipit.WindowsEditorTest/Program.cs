using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;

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
        Console.WriteLine("Offscreen editor privacy and editable project proofs passed.");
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
