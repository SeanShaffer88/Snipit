using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using Snipit;
using Snipit.Core;
using Snipit.Native;

internal static partial class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--recording-audio-contract"])
        {
            TestRecordingAudioContract();
            return;
        }
        if (args is ["--recording-audio-mux-test", var audioFolder, var silentFixture, var audioFfmpeg])
        {
            TestRecordingAudioContract();
            System.Threading.Tasks.Task.Run(() => TestSyntheticAudioMuxAsync(audioFolder, silentFixture, audioFfmpeg)).GetAwaiter().GetResult();
            return;
        }
        if (args is ["--physical-display-coordinates"])
        {
            TestPhysicalDisplayCoordinates();
            return;
        }
        if (args is ["--settings-layout"])
        {
            TestAdaptiveSettingsComponents();
            Console.WriteLine("Offscreen adaptive Settings layout and local tab order passed.");
            return;
        }
        if (args is ["--recording-encoder"])
        {
            TestRecordingEncoderControls();
            Console.WriteLine("Offscreen recorder encoder control and request routing passed.");
            return;
        }
        if (args is ["--capture-routing"])
        {
            TestRadialLauncherAndPalette();
            Console.WriteLine("Offscreen launcher command routing passed.");
            return;
        }
        if (args is ["--launcher-previews", var previewFolder])
        {
            RenderLauncherPreviews(previewFolder);
            return;
        }
        if (args is ["--scrolling-target", var bar])
        {
            RunScrollingTarget(bar == "bar");
            return;
        }
        if (args is ["--scrolling-visible"])
        {
            Environment.ExitCode = TestScrollingVisible();
            return;
        }
        if (args is [var mode, var input, var silent, var ffmpeg, var folder] && mode is "--recording-review" or "--recording-review-visible")
        {
            Environment.ExitCode = TestRecordingReview(input, silent, ffmpeg, folder, mode == "--recording-review-visible");
            return;
        }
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
        TestProjectLibraryRoundTrip();
        TestPortableLibraryRelocation();
        TestDrawing();
        TestAnnotationColors();
        TestRememberedAnnotationColor();
        TestCropAndAdjustments();
        TestSmallerCopy();
        TestCanvasResize();
        TestFillSession();
        TestFillToolbarAndKeyboard();
        TestStripCut();
        TestTextWatermark();
        TestScreenRuler();
        TestMsiRemoval();
        Console.WriteLine("Offscreen MSI Print Screen recovery proofs passed.");
        TestMenuCapture();
        TestRadialLauncherAndPalette();
        TestAdaptiveSettingsComponents();
        TestRecordingEncoderControls();
        TestRecordingAudioContract();
        Console.WriteLine("Offscreen adaptive Settings control arrangement and section selection passed.");
        Console.WriteLine("Offscreen radial visual hit ownership, command palette filtering and Windows automation passed.");
        Console.WriteLine("Offscreen menu-capture launcher and cancellation proofs passed.");
        Console.WriteLine("Offscreen editor privacy, editable project, drawing, Fill, and measurement proofs passed.");
    }

    private static void TestPortableLibraryRelocation()
    {
        var scratch = Directory.CreateTempSubdirectory("snipit-portable-library-");
        try
        {
            string oldData = Directory.CreateDirectory(Path.Combine(scratch.FullName, "Old", "Data")).FullName;
            string newData = Directory.CreateDirectory(Path.Combine(scratch.FullName, "New", "Data")).FullName;
            string captures = Directory.CreateDirectory(Path.Combine(oldData, "Captures")).FullName;
            string movedCaptures = Directory.CreateDirectory(Path.Combine(newData, "Captures")).FullName;
            string oldIndex = Path.Combine(oldData, "capture-library.json");
            string newIndex = Path.Combine(newData, "capture-library.json");
            string image = Path.Combine(captures, "Tagged snapshot.png");
            string project = Path.Combine(captures, "Editable board.snipit");
            string external = Path.Combine(Directory.CreateDirectory(oldData + "-outside").FullName, "External.png");
            Exporter.Save(CreateSession().Flatten(), new Preferences(), image);
            File.Copy(image, external);
            // Seed an absolute-only index as written by the old release.
            var old = new CaptureLibrary(oldIndex);
            Require(CaptureLibrary.TrackSaved(image, LibraryKind.Image, old), "Could not seed the legacy capture.");
            old.SetTags(old.List(captures).Single(), "before update");

            var portable = new CaptureLibrary(oldIndex, oldData);
            var session = CreateSession();
            Require(EditorDocument.SaveTracked(project, session.BaseBitmap, session.Shapes, session.NextStep, portable),
                "Save and track a portable project.");
            Require(CaptureLibrary.TrackSaved(external, LibraryKind.Image, portable), "Track an external capture.");
            portable.SetTags(portable.List(captures).Single(e => e.Path == project), "board");

            File.Copy(oldIndex, newIndex);
            string movedImage = Path.Combine(movedCaptures, Path.GetFileName(image));
            string movedProject = Path.Combine(movedCaptures, Path.GetFileName(project));
            File.Copy(image, movedImage);
            File.Copy(project, movedProject);
            var originalIndex = File.ReadAllBytes(newIndex);
            var newLibrary = new CaptureLibrary(newIndex, newData);
            var entries = newLibrary.List(movedCaptures);
            Require(entries.Count == 3 && entries.Any(e => e.Path == external)
                && entries.All(e => e.Path != image && e.Path != project),
                "Portable entries must use the new Data folder even if the old files exist. External paths must not move.");
            Require(entries.Single(e => e.Path == movedImage).Tags.SequenceEqual(new[] { "before update" }),
                "A legacy capture must keep its tag when a write upgrades the entry.");
            var projectEntry = entries.Single(e => e.Path == movedProject);
            var reopened = EditorDocument.Open(projectEntry.Path);
            Require(projectEntry.Tags.SequenceEqual(new[] { "board" }) && reopened.Shapes.SequenceEqual(session.Shapes),
                "The relocated index must find the complete, editable project.");
            Require(File.ReadAllBytes(newIndex).SequenceEqual(originalIndex), "Listing must not rewrite the relocated index.");

            File.Delete(movedImage);
            Require(newLibrary.List(movedCaptures).All(e => e.Path != movedImage && e.Path != image),
                "A missing portable capture must not silently fall back to the old package.");
            string invalid = System.Text.Json.JsonSerializer.Serialize(new[] {
                new { Path = external, SavedAt = DateTimeOffset.UtcNow, Kind = LibraryKind.Image,
                    Tags = Array.Empty<string>(), PortablePath = @"..\Data-outside\External.png" } });
            File.WriteAllText(newIndex, invalid);
            bool rejected = false;
            try { _ = newLibrary.List(movedCaptures); }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected && File.ReadAllText(newIndex) == invalid, "A path that escapes Data must be refused without a rewrite.");
        }
        finally { scratch.Delete(recursive: true); }
    }


    private static void TestAnnotationColors()
    {
        var dialog = new AnnotationColorDialog("#2D9CFF");
        static IEnumerable<DependencyObject> Elements(DependencyObject owner)
        {
            foreach (var element in LogicalTreeHelper.GetChildren(owner).OfType<DependencyObject>())
            {
                yield return element;
                foreach (var child in Elements(element)) yield return child;
            }
        }
        var controls = Elements(dialog).ToArray();
        var input = controls.OfType<System.Windows.Controls.TextBox>().Single();
        var apply = controls.OfType<System.Windows.Controls.Button>().Single(button => button.IsDefault);
        Require(input.Focusable && System.Windows.Automation.AutomationProperties.GetName(input) == "Hex colour",
            "The custom RGB input must have a name and accept keyboard focus.");
        var label = controls.OfType<System.Windows.Controls.Label>().Single();
        // Run the same Loaded handler without showing the dialog or taking system focus.
        dialog.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var expectedLabel = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground;
        Require(ReferenceEquals(label.ReadLocalValue(System.Windows.Controls.Control.ForegroundProperty), expectedLabel) &&
            label.Content is "_Hex colour" && ReferenceEquals(label.Target, input),
            "The colour label must use readable theme text and retain its input mnemonic.");
        Require(apply.IsEnabled && controls.OfType<System.Windows.Controls.Button>().Any(button => button.IsCancel),
            "A valid initial colour allows Enter; Esc is available without an edit.");
        foreach (var invalid in new[] { "", "not hex", "##FF00AA", "#00112233", "12345 " })
        {
            input.Text = invalid;
            Require(!apply.IsEnabled && dialog.CandidateColor is null, "An invalid RGB value must not be applied.");
        }
        input.Text = " #fa0 ";
        Require(apply.IsEnabled && dialog.CandidateColor == "#FFAA00" &&
            controls.OfType<System.Windows.Controls.TextBlock>().Any(el => el.Text == "Preview: #FFAA00"),
            "The short input expands to an uppercase RGB preview; typing does not commit.");

        var session = CreateSession();
        var priorShape = session.Shapes.Single();
        var untouched = new EditShape(EditShapeKind.Step, 1, 28, 1, 28, "#2D9CFF", 4, Number: 1);
        session.Add(untouched);
        int history = session.HistoryDepth;
        Require(!session.Recolor(-1, "#FFAA00") && session.HistoryDepth == history && session.Shapes[0] == priorShape,
            "A style choice with no selected shape must not change existing annotations.");
        Require(session.Recolor(0, "#FFAA00") && session.Shapes[0] == priorShape with { Color = "#FFAA00" } &&
            session.Shapes[1] == untouched && session.HistoryDepth == history + 1, "Only the selected shape gets one colour edit.");
        Require(!session.Recolor(0, "#ffaa00") && session.HistoryDepth == history + 1,
            "Applying the same RGB colour again must not add an undo step.");
        Require(session.Undo() && session.Shapes[0] == priorShape && session.Shapes[1] == untouched,
            "Undo must restore the selected shape's original colour.");
        dialog.Close();
        Console.WriteLine("Offscreen custom annotation colour theme, validation, preview, and undo proofs passed.");
    }

    private static void TestMsiRemoval()
    {
        var dir = Directory.CreateTempSubdirectory("snipit-msi-removal-test-");
        var path = Path.Combine(dir.FullName, "settings.json");
        try
        {
            int reads = 0, writes = 0;
            int? switchValue = 0;
            int? Read() { reads++; return switchValue; }
            void Write(int? value) { writes++; switchValue = value; }
            Require(!MsiRemoval.RestoreRecordedState(path, Read, Write) && reads == 0 && writes == 0
                && !File.Exists(path), "Absent settings must not touch Print Screen or create a file.");
            const string settings = """{"PrintScreenPriorRecorded":false,"OtherField":{"Keep":true}}""";
            File.WriteAllText(path, settings);
            Require(!MsiRemoval.RestoreRecordedState(path, Read, Write) && reads == 0 && writes == 0
                && File.ReadAllText(path) == settings, "An unrecorded switch must leave the settings bytes alone.");

            foreach (int previous in new[] { -1, 0, 1 })
            {
                File.WriteAllText(path, $$$"""{"PrintScreenPriorRecorded":true,"PrintScreenSnippingPrior":{{{previous}}},"OtherField":{"Keep":true}}""");
                switchValue = 0;
                Require(MsiRemoval.RestoreRecordedState(path, Read, Write) && switchValue == (previous < 0 ? null : previous),
                    "The exact prior switch, including an absent value, must be restored.");
                using var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
                Require(!saved.RootElement.GetProperty("PrintScreenPriorRecorded").GetBoolean()
                    && saved.RootElement.GetProperty("OtherField").GetProperty("Keep").GetBoolean(),
                    "A successful restore must clear the record and preserve unrelated settings.");
            }
            foreach (string invalid in new[] { "{", """{"PrintScreenPriorRecorded":true}""", """{"PrintScreenPriorRecorded":"no"}""" })
            {
                File.WriteAllText(path, invalid);
                int previousWrites = writes;
                bool refused = false;
                try { MsiRemoval.RestoreRecordedState(path, Read, Write); }
                catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException) { refused = true; }
                Require(refused && File.ReadAllText(path) == invalid && writes == previousWrites,
                    "Malformed settings or a missing prior value must refuse removal without writing settings or the switch.");
            }
            const string recordedOne = """{"PrintScreenPriorRecorded":true,"PrintScreenSnippingPrior":1}""";
            File.WriteAllText(path, recordedOne);
            switchValue = 0;
            bool rejected = false;
            try { MsiRemoval.RestoreRecordedState(path, Read, _ => { }); }
            catch (IOException) { rejected = true; }
            Require(rejected && File.ReadAllText(path) == recordedOne, "A failed read-back must keep the recovery record.");
        }
        finally
        {
            foreach (var file in dir.EnumerateFiles()) file.Delete();
            dir.Delete();
        }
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

    private static void TestProjectLibraryRoundTrip()
    {
        var folder = Directory.CreateTempSubdirectory("snipit-library-project-proof-");
        try
        {
            string index = Path.Combine(folder.FullName, "library.json");
            var library = new CaptureLibrary(index);
            string originalPath = Path.Combine(folder.FullName, "Factory guide.snipit");
            string maskedPath = Path.Combine(folder.FullName, "Shared guide.snipit");
            // Do not discover or index any project that was not saved through the editor.
            string untracked = Path.Combine(folder.FullName, "20261214-112233.snipit");
            var board = EditorDocument.CreateWhiteboard(420, 180);
            EditorDocument.Save(untracked, board, [], 1);
            Require(library.List(folder.FullName).Count == 0, "The Library must not discover unrelated project files.");

            var session = new EditSession(board);
            var callout = new EditShape(EditShapeKind.Callout, 22, 103, 87, 115, "#4060FF", 3, Text: "Check the panel");
            session.Add(callout);
            Require(EditorDocument.SaveTracked(originalPath, session.BaseBitmap, session.Shapes, session.NextStep, library),
                "Saving an editable project must put it in the Library.");
            var card = new CaptureLibrary(index).List(folder.FullName).Single();
            Require(card.Kind == LibraryKind.Project && card.Path == originalPath, "Find the exact saved project as a Project.");
            library.SetTags(card, "Guide");
            var original = EditorDocument.Open(card.Path);
            var reopened = new EditSession(original.Image, shapes: original.Shapes, nextStep: original.NextStep);
            Require(!reopened.CanUndo && reopened.Shapes.Single() == callout, "The Library project must reopen with an editable callout.");
            var changed = callout with { Text = "Check the switch" };
            reopened.Replace(0, changed);
            Require(EditorDocument.SaveTracked(card.Path, reopened.BaseBitmap, reopened.Shapes, reopened.NextStep, library),
                "Saving again must update the same Library entry.");
            card = new CaptureLibrary(index).List(folder.FullName).Single();
            Require(card.Tags.SequenceEqual(new[] { "Guide" }) && CaptureLibrary.Matches(card, "Factory")
                && CaptureLibrary.Matches(card, "guide") && EditorDocument.Open(card.Path).Shapes.Single() == changed,
                "Save again must retain tags and the revised annotation, without a second Library entry.");

            byte[] priorProject = File.ReadAllBytes(originalPath);
            const string privateText = "SYNTHETIC_PRIVATE";
            var share = new EditSession(board);
            share.Add(new EditShape(EditShapeKind.Text, 27, 24, 27, 24, "#A02020", 4, Text: privateText));
            var mask = new RectPx(18, 16, 300, 55);
            Require(share.ApplyRedaction(mask) && share.Shapes.Count == 0,
                "Redaction must flatten the old annotations before covering the displayed pixels.");
            var newLabel = new EditShape(EditShapeKind.Callout, 38, 100, 106, 110, "#4060FF", 3, Text: "Share this copy");
            share.Add(newLabel);
            Require(EditorDocument.SaveTracked(maskedPath, share.BaseBitmap, share.Shapes, share.NextStep, library),
                "The redacted copy must have its own Library entry.");
            var redactedCard = new CaptureLibrary(index).List(folder.FullName).Single(el => el.Path == maskedPath);
            var safe = EditorDocument.Open(redactedCard.Path);
            var edited = new EditSession(safe.Image, shapes: safe.Shapes, nextStep: safe.NextStep);
            Require(edited.Shapes.Single() == newLabel && !edited.CanUndo && !edited.Undo(),
                "Only the new label must be editable. The redaction and old undo states must not be reversible.");
            var moved = ShapeTransform.Move(newLabel, 8, 12);
            edited.Replace(0, moved);
            Require(edited.Shapes.Single() == moved && edited.Undo() && edited.Shapes.Single() == newLabel
                && !edited.CanUndo && edited.Redo(), "Only the new post-reopen edit may be undone or redone.");
            using (var zip = ZipFile.OpenRead(maskedPath))
            using (var json = new StreamReader(zip.GetEntry("annotations.json")!.Open()))
                Require(zip.Entries.Count == 2 && !json.ReadToEnd().Contains(privateText, StringComparison.OrdinalIgnoreCase),
                    "The editable file must not keep the old annotation text or extra archive entries.");

            string exportedPath = Path.Combine(folder.FullName, "shared.png");
            using (var stream = File.Create(exportedPath))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(edited.Flatten()));
                encoder.Save(stream);
            }
            using (var stream = File.OpenRead(exportedPath))
            {
                var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var png = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
                byte[] covered = new byte[mask.Width * mask.Height * 4];
                png.CopyPixels(new Int32Rect(mask.X, mask.Y, mask.Width, mask.Height), covered, mask.Width * 4, 0);
                for (int i = 0; i < covered.Length; i += 4)
                    Require(covered[i] == 0 && covered[i + 1] == 0 && covered[i + 2] == 0 && covered[i + 3] == 255,
                        "Every covered pixel must remain opaque black in the flattened export.");
                Require(Pixel(png, 417, 177).SequenceEqual(new byte[] { 255, 255, 255, 255 }),
                    "Export must not change the pixels outside the tools.");
            }

            Require(File.ReadAllBytes(originalPath).SequenceEqual(priorProject),
                "Saving a separate redacted copy must not change an earlier project.");
            File.Delete(maskedPath);
            Require(new CaptureLibrary(index).List(folder.FullName).Single().Path == originalPath,
                "The Library must not offer a missing project.");
            Console.WriteLine("Project Library and editable redaction round trips passed.");
        }
        finally
        {
            foreach (var file in folder.EnumerateFiles()) file.Delete();
            folder.Delete();
        }
    }

    private static void TestSmallerCopy()
    {
        Require(SmallerCopy.TryGetSize("101", 401, 201, out int w, out int h) && w == 101 && h == 51,
            "Height must use the original proportions, rounded to pixels.");
        Require(SmallerCopy.TryGetSize("1", 500, 1, out w, out h) && w == 1 && h == 1,
            "A one-row image keeps at least one row.");
        Require(!SmallerCopy.TryGetSize("200", 200, 200, out _, out _)
            && !SmallerCopy.TryGetSize("201", 200, 200, out _, out _)
            && !SmallerCopy.TryGetSize("0", 200, 200, out _, out _)
            && !SmallerCopy.TryGetSize("17.5", 200, 200, out _, out _)
            && !SmallerCopy.TryGetSize(null, 200, 200, out _, out _)
            && !SmallerCopy.TryGetSize("5000", 8000, 8000, out _, out _)
            && !SmallerCopy.TryGetSize("50", 100, 100000, out _, out _),
            "Do not accept enlargement, invalid widths or an unbounded render.");
        var source = new EditSession(EditorDocument.CreateWhiteboard(240, 120));
        Require(source.ApplyRedaction(new RectPx(0, 0, 80, 120)), "Could not redact the fixture.");
        source.Add(new EditShape(EditShapeKind.Line, 145, 60, 205, 60, "#FF0000", 10));
        var original = source.Snapshot();
        int undo = source.HistoryDepth;
        BitmapSource smaller = Task.Run(() => SmallerCopy.Render(original.Base, original.Shapes, 120, 60)).GetAwaiter().GetResult();
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(smaller));
        encoder.Save(png);
        png.Position = 0;
        var output = BitmapDecoder.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Require(output.PixelWidth == 120 && output.PixelHeight == 60, "Decoded PNG must have the requested size.");
        Require(Pixel(output, 15, 30).SequenceEqual(new byte[] { 0, 0, 0, 255 }),
            "Redacted pixels must stay opaque black in the smaller file.");
        Require(Pixel(output, 90, 30).SequenceEqual(new byte[] { 0, 0, 255, 255 }),
            "The exported line must follow the reduced image scale.");
        Require(ReferenceEquals(original.Base, source.BaseBitmap) && source.Width == 240 && source.Height == 120
            && source.Shapes.SequenceEqual(original.Shapes) && source.HistoryDepth == undo && source.CanUndo,
            "Export must not edit the master, flatten its annotations, or change its undo history.");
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

    private static void TestMenuCapture()
    {
        var screen = MonitorEnumerator.Refresh(log: false).First(m => m.Bounds.Width > 100 && m.Bounds.Height > 100);
        var commands = new List<string>();
        var launcher = new CaptureLauncherWindow(screen, action => action(), commands.Add);
        try
        {
            var buttons = LauncherButtons((DependencyObject)launcher.Content).ToArray();
            Require(buttons.Length == 7, "The launcher must expose the direct scrolling-capture action.");
            Button menu = buttons.Single(b => AutomationProperties.GetName(b) == "Capture a menu");
            Require(buttons[1] == menu && menu.Focusable && System.Windows.Input.KeyboardNavigation.GetIsTabStop(menu),
                "The named menu capture button must be the next keyboard stop after Capture.");
            var peer = new ButtonAutomationPeer(menu);
            Require(peer.GetName() == "Capture a menu" && peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider,
                "The menu capture button must have a named Windows accessibility action.");
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Require(commands.SequenceEqual([CommandIds.CaptureMenu]), "Automation must invoke only the menu capture command.");
            Button scrolling = buttons.Single(b => AutomationProperties.GetName(b) == "Scrolling capture");
            Require(buttons[2] == scrolling && scrolling.Focusable && System.Windows.Input.KeyboardNavigation.GetIsTabStop(scrolling),
                "Scrolling capture follows menu capture in keyboard order.");
            var scrollPeer = new ButtonAutomationPeer(scrolling);
            Require(scrollPeer.GetPattern(PatternInterface.Invoke) is IInvokeProvider, "Scrolling capture exposes Windows automation.");
            ((IInvokeProvider)scrollPeer.GetPattern(PatternInterface.Invoke)!).Invoke();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Require(commands.SequenceEqual([CommandIds.CaptureMenu, CommandIds.CaptureScrolling]), "Scrolling launch uses the existing command.");
        }
        finally { launcher.Close(); }

        var box = screen.Bounds;
        var prefs = new Preferences { DefaultDelaySeconds = 0 };
        using var overlays = new OverlayHost([], OverlayStyle.From(prefs, false));
        using var hook = new InputHook();
        using var uia = new UiaWorker();
        var context = new PickerContext
        {
            Hook = hook, Overlays = overlays, Prefs = prefs, Uia = uia,
            DelaySeconds = DelayCycle.ForMenu(prefs.DefaultDelaySeconds),
        };
        var picker = new RegionPicker(context, captureOnRelease: true, menuCapture: true);
        // Replay ordinary handlers, not injected OS events; no hook starts and no screen capture runs.
        var selection = picker.RunAsync(CancellationToken.None);
        Require(hook.KeyDown!(0x46) && hook.KeyDown!(0x20) && hook.KeyDown!(0x41)
            && !selection.IsCompleted && context.DelaySeconds == 5,
            "Full-screen, Space and multi-area keys cannot change this one-area delayed route.");
        hook.LeftDown!(box.X + 15, box.Y + 17);
        hook.Move!(box.X + 76, box.Y + 54);
        hook.LeftUp!(box.X + 76, box.Y + 54);
        var chosen = selection.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        Require(chosen.Kind == PickKind.Picked && chosen.Result?.Rect == new RectPx(box.X + 15, box.Y + 17, 61, 37)
            && chosen.Result is { Meta.Mode: "Menu", Resolve: null, Areas: null },
            "Only the exact chosen physical rectangle may reach the countdown; there is no full-screen fallback.");
        Require(hook.LeftDown is null && hook.KeyDown is null && prefs.DefaultDelaySeconds == 0,
            "Finish clears picker handlers without persisting the one-time delay.");
        var cancelled = picker.RunAsync(CancellationToken.None);
        hook.KeyDown!(0x1B);
        Require(cancelled.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult().Kind == PickKind.Cancel
            && hook.KeyDown is null, "Escape in the picker cannot produce a selection to capture.");

        var ticks = new List<int>();
        Require(DelayTimer.CountAsync(context.DelaySeconds, ticks.Add, _ => Task.CompletedTask, CancellationToken.None)
            .GetAwaiter().GetResult() && ticks.SequenceEqual([5, 4, 3, 2, 1]),
            "The countdown completes once after five ordered one-second ticks.");
        ticks.Clear();
        using var deadline = new CancellationTokenSource();
        var countdown = DelayTimer.CountAsync(30, ticks.Add, token => Task.Delay(Timeout.Infinite, token), deadline.Token);
        Require(!countdown.IsCompleted && !DelayTimer.CancelOnEscape(0x0D, deadline),
            "Menu keystrokes are not consumed during the countdown.");
        Require(DelayTimer.CancelOnEscape(0x1B, deadline)
            && !countdown.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult()
            && ticks.SequenceEqual([30]),
            "Escape ends the wait without authorizing the capture or emitting another tick.");
        ticks.Clear();
        Require(!DelayTimer.CountAsync(5, ticks.Add, _ => Task.CompletedTask, deadline.Token).GetAwaiter().GetResult()
            && ticks.Count == 0, "An already-cancelled countdown must not announce a capture.");
    }

    /// <summary>Render the real WPF visuals without opening a window or reading the desktop.</summary>
    private static void RenderLauncherPreviews(string folder)
    {
        var output = Directory.CreateDirectory(folder);
        var screen = new MonitorInfo(1, new RectPx(0, 0, 1024, 768), 96, true, "synthetic");
        var radial = new RadialCaptureLauncherWindow(screen, 512, 384, _ => { }, _ => { });
        var palette = new TrayOverlayWindow(screen, 990, 745,
            id => (id != CommandIds.RecordStop, false, id), _ => { }, _ => { });
        try
        {
            Render((FrameworkElement)radial.Content, "radial.png", 326, 374);
            Render((FrameworkElement)palette.Content, "palette.png", 344, 322);
        }
        finally { radial.Close(); palette.Close(); }

        var editor = new RadialLayoutEditor(RadialLayout.DefaultIds());
        var host = new Window { Content = editor };
        try
        {
            TesselTheme.ApplySettings(host, new SettingsChrome(LauncherAppearance.Dark, LauncherAppearance.Blue));
            Render(editor, "radial-settings.png", 480, 720);
        }
        finally { host.Close(); }

        foreach (int count in new[] { 6, 7 })
        {
            var metrics = RadialMetrics.For(count);
            foreach (string theme in new[] { LauncherAppearance.Dark, LauncherAppearance.Light })
            {
                var ring = new RadialCaptureLauncherWindow(screen, 512, 384, _ => { }, _ => { },
                    RadialLayout.DefaultIds(count), count, theme, LauncherAppearance.Violet);
                try { Render((FrameworkElement)ring.Content, $"radial-{count}-{theme.ToLowerInvariant()}.png", (int)metrics.Diameter, (int)metrics.SurfaceHeight); }
                finally { ring.Close(); }
            }
        }

        void Render(FrameworkElement visual, string name, int width, int height)
        {
            visual.Measure(new Size(width, height));
            visual.Arrange(new Rect(0, 0, width, height));
            visual.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = new FileStream(Path.Combine(output.FullName, name), FileMode.CreateNew, FileAccess.Write);
            encoder.Save(file);
        }
    }

    private static void TestRadialLauncherAndPalette()
    {
        var screen = MonitorEnumerator.Refresh(log: false).First(m => m.Bounds.Width > 100 && m.Bounds.Height > 100);
        var commands = new List<string>();
        var launcher = new RadialCaptureLauncherWindow(screen, screen.Bounds.X + screen.Bounds.Width / 2,
            screen.Bounds.Y + screen.Bounds.Height / 2, action => action(), commands.Add);
        try
        {
            var buttons = LauncherButtons((DependencyObject)launcher.Content).ToArray();
            var expected = new[] { LauncherActions.Center }.Concat(LauncherActions.Wedges).Append(LauncherActions.Primary[6]).ToArray();
            Require(buttons.Length == expected.Length, "The radial launcher exposes exactly seven accessible buttons.");
            // WPF hit-testing must use the actual shape, not stacked rectangular buttons.
            var view = (FrameworkElement)launcher.Content;
            view.Measure(new Size(326, 374));
            view.Arrange(new Rect(0, 0, 326, 374));
            view.UpdateLayout();
            var samplePoints = new[] { new Point(163, 163) }.Concat(Enumerable.Range(0, 5).Select(i =>
            {
                double a = (-90 + i * 72) * Math.PI / 180;
                return new Point(163 + 115 * Math.Cos(a), 163 + 115 * Math.Sin(a));
            })).Append(new Point(163, 350)).ToArray();
            for (int i = 0; i < samplePoints.Length; i++)
            {
                var hit = VisualTreeHelper.HitTest(view, samplePoints[i])?.VisualHit;
                while (hit is not null and not Button) hit = VisualTreeHelper.GetParent(hit) as Visual;
                Require(ReferenceEquals(hit, buttons[i]), $"Radial shape {i} must own its own point, not another button's bounding box.");
            }
            for (int i = 0; i < expected.Length; i++)
            {
                var button = buttons[i];
                var peer = new ButtonAutomationPeer(button);
                Require(peer.GetName() == expected[i].Label && button.Focusable, "Radial button exposes a keyboard and accessibility name.");
                Require(peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider, "Radial button exposes a native invoke pattern.");
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            Require(commands.SequenceEqual(expected.Select(a => a.Id)), "Every radial button invokes only its registered command.");
        }
        finally { launcher.Close(); }

        TestRadialThemedLabels();
        TestExpandedRadial(screen);
        TestOriginCommandDispatch();

        // The Settings editor uses real WPF controls and a private layout copy. Exercise
        // a center/sector swap, replace a slot, invoke the customized launcher, then reset.
        var editor = new RadialLayoutEditor(RadialLayout.DefaultIds());
        var countChoice = Descendants(editor).OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "Outer tools");
        var choices = Descendants(editor).OfType<ComboBox>().Where(c => c.Visibility == Visibility.Visible && c != countChoice).ToArray();
        Require(choices.Length == RadialLayout.SlotCount, "Settings exposes six real position selectors.");
        Require(choices.Select(AutomationProperties.GetName).SequenceEqual(RadialLayout.Positions.Select(p => p + " radial tool")),
            "Every position has an accessible name and clockwise order.");
        choices[0].SelectedValue = CommandIds.CaptureText;
        Require(editor.ToolIds[0] == CommandIds.CaptureText && editor.ToolIds[3] == CommandIds.CaptureToolbox
            && (string)choices[3].SelectedValue == CommandIds.CaptureToolbox,
            "Selecting a tool already on the menu swaps the matching real controls.");
        choices[2].SelectedValue = CommandIds.RecordAudioOptions;
        string[] custom = editor.ToolIds;
        commands.Clear();
        var customized = new RadialCaptureLauncherWindow(screen, screen.Bounds.X + screen.Bounds.Width / 2,
            screen.Bounds.Y + screen.Bounds.Height / 2, action => action(), commands.Add, custom);
        try
        {
            var customButtons = LauncherButtons((DependencyObject)customized.Content).ToArray();
            var actions = RadialLayout.Actions(custom);
            Require(customButtons.Take(RadialLayout.SlotCount).Select(AutomationProperties.GetName).SequenceEqual(actions.Select(a => a.Label)),
                "Configured center and clockwise wedge labels match the stored positions.");
            foreach (var button in customButtons)
            {
                var peer = new ButtonAutomationPeer(button);
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            Require(commands.SequenceEqual(custom.Append(CommandIds.AppSettings)), "Configured slots invoke only their exact existing commands; Settings stays fixed.");
        }
        finally { customized.Close(); }
        var reset = Descendants(editor).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Reset radial menu to defaults");
        var resetPeer = new ButtonAutomationPeer(reset);
        ((IInvokeProvider)resetPeer.GetPattern(PatternInterface.Invoke)!).Invoke();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Require(editor.ToolIds.SequenceEqual(RadialLayout.DefaultIds()), "Accessible reset restores the exact default layout.");
        Require(custom[0] == CommandIds.CaptureText && custom[2] == CommandIds.RecordAudioOptions,
            "The editor cannot mutate an earlier settings snapshot.");
        countChoice.SelectedItem = 7;
        var expandedChoices = Descendants(editor).OfType<ComboBox>().Where(c => c.Visibility == Visibility.Visible && c != countChoice).ToArray();
        Require(expandedChoices.Length == 8 && editor.OuterCount == 7 &&
            expandedChoices.Select(AutomationProperties.GetName).SequenceEqual(RadialLayout.PositionsFor(7).Select(p => p + " radial tool")),
            "Settings expansion exposes exactly eight labeled selectors (center and seven outer tools).");
        expandedChoices[7].SelectedValue = CommandIds.CaptureText;
        Require(editor.ToolIds[7] == CommandIds.CaptureText && editor.ToolIds.Distinct().Count() == 8,
            "An extra wedge can swap with a pre-existing tool.");
        var expandedIds = editor.ToolIds;
        countChoice.SelectedItem = 5;
        Require(editor.ToolIds.SequenceEqual(expandedIds.Take(6)), "Reducing retains the first six configured positions.");

        static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var descendant in Descendants(child)) yield return descendant;
            }
        }

        commands.Clear();
        var palette = new TrayOverlayWindow(screen, screen.Bounds.Right - 12, screen.Bounds.Bottom - 12,
            id => (id != CommandIds.RecordStop, id == CommandIds.CaptureQuickModeToggle, id), action => action(), commands.Add);
        try
        {
            var buttons = LauncherButtons((DependencyObject)palette.Content).ToArray();
            Require(buttons.Length == LauncherActions.Palette.Count, "The palette includes every executable command, not just seven primary rows.");
            var primary = buttons.Take(7).ToArray();
            Require(primary.Select(AutomationProperties.GetName).SequenceEqual(LauncherActions.Primary.Select(a => a.Label)),
                "The primary palette rows match the reference order.");
            Require(primary.Select(AutomationProperties.GetAcceleratorKey).SequenceEqual(Enumerable.Range(1, 7).Select(i => $"Ctrl+{i}")),
                "Palette primary shortcuts are exposed to Windows accessibility.");
            var capturePeer = new ButtonAutomationPeer(primary[0]);
            ((IInvokeProvider)capturePeer.GetPattern(PatternInterface.Invoke)!).Invoke();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Require(commands.SequenceEqual([CommandIds.CaptureOpen]), "Primary Capture invokes the configured launcher, not the legacy toolbox.");
            commands.Clear();
            palette.Close();
            palette = new TrayOverlayWindow(screen, screen.Bounds.Right - 12, screen.Bounds.Bottom - 12,
                id => (id != CommandIds.RecordStop, id == CommandIds.CaptureQuickModeToggle, id), action => action(), commands.Add);
            var search = FindSearch((DependencyObject)palette.Content);
            Require(search is not null && AutomationProperties.GetName(search) == "Search commands", "The palette search is named for Windows accessibility.");
            search!.Text = "scrolling";
            var filtered = LauncherButtons((DependencyObject)palette.Content).ToArray();
            Require(filtered.Length == 1 && AutomationProperties.GetName(filtered[0]) == "Scrolling capture",
                "Typing a search term filters the real WPF rows.");
            var peer = new ButtonAutomationPeer(filtered[0]);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Require(commands.SequenceEqual([CommandIds.CaptureScrolling]), "Filtered result invokes only its existing command.");
        }
        finally { palette.Close(); }

        static TextBox? FindSearch(DependencyObject parent)
        {
            if (parent is TextBox box) return box;
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
                if (FindSearch(child) is { } found) return found;
            return null;
        }
    }

    private static void TestOriginCommandDispatch()
    {
        var contexts = new List<CaptureLauncherOrigin>();
        var pending = new TaskCompletionSource<bool>();
        var host = new CommandHost((_, _, _) => throw new InvalidOperationException("Unexpected notification"));
        host.Register(new CommandDef("test.capture", "Test", "Capture", "Synthetic command only"), origin =>
        {
            contexts.Add(origin);
            return pending.Task;
        });
        var radial = new CaptureLauncherOrigin(LauncherActions.Radial, -700, 250);
        host.Run("test.capture", radial);
        Require(host.IsExecuting && contexts.SequenceEqual([radial]), "Contextual command captures the immutable launcher origin.");
        pending.SetResult(true);
        Require(SpinWait.SpinUntil(() => !host.IsExecuting, 1000), "Completed contextual command releases the in-flight upgrade guard.");
        host.Run("test.capture");
        Require(contexts.Count == 2 && !contexts[1].CanReturn && SpinWait.SpinUntil(() => !host.IsExecuting, 1000),
            "Later direct command receives no stale origin and leaves upgrade guard idle.");
        var classic = new CaptureLauncherOrigin(LauncherActions.Bar, 800, 120);
        pending = new TaskCompletionSource<bool>();
        host.Run("test.capture", classic);
        pending.SetCanceled();
        Require(SpinWait.SpinUntil(() => !host.IsExecuting, 1000) && contexts.Last() == classic, "Canceled contextual command releases the guard.");
    }

    private static void TestExpandedRadial(MonitorInfo actualScreen)
    {
        var screen = actualScreen with { Dpi = 96 };
        foreach (int count in new[] { 6, 7 })
        {
            var metrics = RadialMetrics.For(count);
            var commands = new List<string>();
            var ids = RadialLayout.DefaultIds(count);
            var window = new RadialCaptureLauncherWindow(screen, screen.Bounds.X + screen.Bounds.Width / 2,
                screen.Bounds.Y + screen.Bounds.Height / 2, action => action(), commands.Add,
                ids, count, LauncherAppearance.Light, LauncherAppearance.Violet);
            try
            {
                var view = (FrameworkElement)window.Content;
                Require(view is Viewbox, "The expanded ring fits this normal-size test work area.");
                view.Measure(new Size(metrics.Diameter, metrics.SurfaceHeight));
                view.Arrange(new Rect(0, 0, metrics.Diameter, metrics.SurfaceHeight));
                view.UpdateLayout();
                var buttons = LauncherButtons(view).ToArray();
                Require(buttons.Length == count + 2, "Expanded ring contains center, every wedge, and fixed Settings.");
                var samples = new[] { new Point(metrics.Center, metrics.Center) }.Concat(Enumerable.Range(0, count).Select(i =>
                {
                    double a = RadialLayout.Angle(i, count) * Math.PI / 180;
                    return new Point(metrics.Center + metrics.LabelRadius * Math.Cos(a), metrics.Center + metrics.LabelRadius * Math.Sin(a));
                })).Append(new Point(metrics.Center, metrics.SettingsTop + 16)).ToArray();
                for (int i = 0; i < samples.Length; i++)
                {
                    var hit = VisualTreeHelper.HitTest(view, samples[i])?.VisualHit;
                    while (hit is not null and not Button) hit = VisualTreeHelper.GetParent(hit) as Visual;
                    Require(ReferenceEquals(hit, buttons[i]), $"Expanded sector {i} owns its actual hit region.");
                    var peer = new ButtonAutomationPeer(buttons[i]);
                    Require(peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider && buttons[i].Focusable,
                        "Expanded sector exposes Invoke and keyboard focus.");
                    ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                }
                Require(commands.SequenceEqual(ids.Append(CommandIds.AppSettings)), "Expanded ring dispatch is exact.");
            }
            finally { window.Close(); }
        }

        // A scaled-down work area must expose the same controls as a list rather than a tiny ring.
        var compactScreen = actualScreen with { Dpi = (uint)Math.Max(384, Math.Ceiling(actualScreen.Bounds.Width / 200d * 96)) };
        var compact = new RadialCaptureLauncherWindow(compactScreen, actualScreen.Bounds.X, actualScreen.Bounds.Y,
            action => action(), _ => { }, RadialLayout.DefaultIds(7), 7);
        try
        {
            Require(compact.Content is Border, "Tiny/high-DPI work area switches to compact list.");
            var buttons = LauncherButtons((DependencyObject)compact.Content).ToArray();
            Require(buttons.Select(AutomationProperties.GetName).SequenceEqual(
                RadialLayout.Actions(null, 7).Select(a => a.Label).Append("Settings")),
                "Fallback keeps every action, label, and fixed Settings in order.");
        }
        finally { compact.Close(); }

        if (SystemParameters.HighContrast) return; // OS palette is intentionally authoritative.
        foreach (string theme in new[] { LauncherAppearance.Dark, LauncherAppearance.Light })
        foreach (string accent in LauncherAppearance.Accents)
        {
            var p = new CompanionPalette(theme, accent);
            string Hex(Brush brush)
            {
                var c = ((SolidColorBrush)brush).Color;
                return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            }
            Require(WcagContrast.Ratio(Hex(p.Text), Hex(p.Surface)) >= 4.5 &&
                WcagContrast.Ratio(Hex(p.Muted), Hex(p.Raised)) >= 4.5 &&
                WcagContrast.Ratio(Hex(p.SelectionText), Hex(p.Selection)) >= 4.5 &&
                WcagContrast.Ratio(Hex(p.Edge), Hex(p.Raised)) >= 3 &&
                WcagContrast.Ratio(Hex(p.Focus), Hex(p.Raised)) >= 3,
                $"{theme}/{accent} actual text, selection and focus colors meet contrast thresholds.");
        }
    }

    private static void TestRadialThemedLabels()
    {
        var editor = new RadialLayoutEditor(RadialLayout.DefaultIds());
        var host = new Window { Content = editor };
        try
        {
            // Use the actual Settings theme rather than WPF's stock ComboBox.
            // The previous test checked SelectedValue and accessibility only,
            // while the themed collapsed presenter rendered LauncherAction.ToString().
            TesselTheme.ApplySettings(host, new SettingsChrome(LauncherAppearance.Dark, LauncherAppearance.Blue));
            var choices = WalkLogical(editor).OfType<ComboBox>().Where(c => c.Visibility == Visibility.Visible &&
                AutomationProperties.GetName(c).EndsWith(" radial tool", StringComparison.Ordinal)).ToArray();
            Require(choices.Length == RadialLayout.SlotCount, "The themed page contains six selectors.");
            Layout();
            for (int i = 0; i < choices.Length; i++)
            {
                AssertSelected(choices[i], RadialLayout.Actions(editor.ToolIds)[i]);
                var items = choices[i].Items.Cast<ComboBoxItem>().ToArray();
                Require(items.Select(x => x.Content as string).SequenceEqual(RadialLayout.Tools.Select(x => x.Label)),
                    "Every dropdown item must contain only its display label.");
                Require(items.Select(x => x.Tag as string).SequenceEqual(RadialLayout.Tools.Select(x => x.Id)),
                    "Every dropdown item retains its stable command identity.");
                foreach (var item in items)
                {
                    if (!SystemParameters.HighContrast) item.Style = choices[i].ItemContainerStyle;
                    item.Measure(new Size(240, 28));
                    item.Arrange(new Rect(0, 0, 240, 28));
                    item.ApplyTemplate();
                    item.UpdateLayout();
                    Require(WalkVisual(item).OfType<TextBlock>().Any(t => t.Text == item.Content as string),
                        "The actual dropdown item template renders its readable label.");
                }
            }

            // Every allowed tool can become the center. Recheck the actual
            // collapsed text visual after each assignment, including swaps.
            foreach (var tool in RadialLayout.Tools)
            {
                choices[0].SelectedValue = tool.Id;
                Layout();
                for (int i = 0; i < choices.Length; i++)
                    AssertSelected(choices[i], RadialLayout.Actions(editor.ToolIds)[i]);
                Require(editor.ToolIds[0] == tool.Id, "The displayed label must retain the assigned ID.");
            }

            void AssertSelected(ComboBox combo, LauncherAction action)
            {
                Require(combo.SelectionBoxItem is string text && text == action.Label,
                    "Selected display content must be the plain action label, not record ToString().");
                if (SystemParameters.HighContrast) return; // stock high-contrast template, no ContentSite contract
                var presenter = combo.Template.FindName("ContentSite", combo) as ContentPresenter;
                Require(presenter is not null, "The real Tessel selected-value presenter is present.");
                presenter!.ApplyTemplate();
                presenter.UpdateLayout();
                var labels = WalkVisual(presenter).OfType<TextBlock>().Select(t => t.Text).ToArray();
                Require(labels.Contains(action.Label) && labels.All(t => !t.Contains("LauncherAction", StringComparison.Ordinal)),
                    "Actual themed collapsed text visual must render only the selected action label.");
            }

            void Layout()
            {
                editor.Measure(new Size(480, 720));
                editor.Arrange(new Rect(0, 0, 480, 720));
                editor.UpdateLayout();
                foreach (var combo in choices) combo.ApplyTemplate();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                editor.UpdateLayout();
            }
        }
        finally { host.Close(); }

        static IEnumerable<DependencyObject> WalkLogical(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var descendant in WalkLogical(child)) yield return descendant;
            }
        }

        static IEnumerable<DependencyObject> WalkVisual(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                yield return child;
                foreach (var descendant in WalkVisual(child)) yield return descendant;
            }
        }
    }
    private static IEnumerable<Button> LauncherButtons(DependencyObject parent)
    {
        if (parent is Button button) { yield return button; yield break; }
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        foreach (var descendant in LauncherButtons(child))
            yield return descendant;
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
