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
    private static void TestTextWatermark()
    {
        TestWatermarkDocument();
        TestWatermarkDialog();
        Console.WriteLine("Offscreen watermark color, alpha, preview, Apply, Cancel, privacy, export, and Undo proofs passed.");
    }

    private static void TestWatermarkDocument()
    {
        const int width = 420, height = 240;
        var session = new EditSession(EditorDocument.CreateWhiteboard(width, height));
        session.Add(new EditShape(EditShapeKind.Text, 320, 181, 320, 181, "#E5484D", 3, Text: "private fixture"));
        Require(session.ApplyRedaction(new RectPx(296, 170, 124, 70)) && session.Shapes.Count == 0, "Could not make the redacted watermark fixture.");
        var line = new EditShape(EditShapeKind.Line, 30, 30, 140, 30, "#2D9CFF", 4);
        session.Add(line);
        var prior = session.Snapshot();
        int undoDepth = session.HistoryDepth;
        byte[] original = CutBgra(prior.Base);

        var options = new WatermarkOptions("CHECK", false, Color.FromRgb(200, 40, 20), 40);
        var layout = TextWatermark.Create(width, height, options)!;
        var alpha = layout.Coverage();
        Require(session.ApplyTextWatermark(options) && session.Width == width && session.Height == height
            && session.HistoryDepth == undoDepth + 1 && session.Shapes.SequenceEqual([line]),
            "Watermark must change only the base in one Undo, without resizing or flattening annotations.");
        byte[] marked = CutBgra(session.BaseBitmap);
        bool fullGlyph = false, allFullGlyphsMatch = true, sameOutsideInk = true, redactedAreaIsOpaque = true, inCorner = true;
        byte[] expectedInk = [8, 16, 80, 255];
        for (int i = 0; i < alpha.Length; i += 4)
        {
            int x = i / 4 % width, y = i / 4 / width;
            if (alpha[i + 3] == 0) sameOutsideInk &= marked.AsSpan(i, 4).SequenceEqual(original.AsSpan(i, 4));
            else inCorner &= x >= 296 && y >= 170;
            if (alpha[i + 3] == 255)
            {
                fullGlyph = true;
                allFullGlyphsMatch &= marked.AsSpan(i, 4).SequenceEqual(expectedInk);
            }
            if (x >= 296 && y >= 170) redactedAreaIsOpaque &= marked[i + 3] == 255;
        }
        Require(fullGlyph && allFullGlyphsMatch && sameOutsideInk && redactedAreaIsOpaque && inCorner,
            "A 40% colored glyph on redaction must add only its tint and leave all other pixels byte-exact.");
        Require(Pixel(session.Flatten(), 60, 30).SequenceEqual(new byte[] { 255, 0x9C, 0x2D, 255 }),
            "The unflattened annotation must still appear above the marked base.");

        var flattened = session.Flatten();
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(flattened));
        encoder.Save(png);
        png.Position = 0;
        var decoded = new PngBitmapDecoder(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Require(CutBgra(decoded).SequenceEqual(CutBgra(flattened)), "A normal PNG must encode the marked image and its visible annotations.");

        var folder = Directory.CreateTempSubdirectory("snipit-watermark-test-");
        string project = Path.Combine(folder.FullName, "marked.snipit");
        try
        {
            EditorDocument.Save(project, session.BaseBitmap, session.Shapes, session.NextStep);
            using (var zip = ZipFile.OpenRead(project))
                Require(zip.Entries.Select(entry => entry.FullName).Order().SequenceEqual(new[] { "annotations.json", "image.png" }),
                    "There must be no hidden original or watermark layer in the saved project.");
            var restored = EditorDocument.Open(project);
            Require(restored.Shapes.SequenceEqual([line]) && CutBgra(restored.Image).SequenceEqual(marked),
                "The reopened project must keep only the marked base and editable surviving annotation.");
        }
        finally { File.Delete(project); folder.Delete(); }

        Require(session.Undo() && CutBgra(session.BaseBitmap).SequenceEqual(original) && session.HistoryDepth == undoDepth
            && session.Shapes.SequenceEqual(prior.Shapes) && Pixel(session.BaseBitmap, 306, 180).SequenceEqual(new byte[] { 0, 0, 0, 255 }),
            "Undo must restore the exact previous base and older redaction.");
        Require(session.Redo() && CutBgra(session.BaseBitmap).SequenceEqual(marked), "Redo must restore the same watermark pixels.");
        var blank = new EditSession(EditorDocument.CreateWhiteboard(width, height));
        Require(!blank.ApplyTextWatermark(options with { Color = Colors.White }) && blank.HistoryDepth == 0
            && !blank.ApplyTextWatermark(options with { Text = "  " }) && !blank.ApplyTextWatermark(options with { Text = "two\nlines" })
            && !blank.ApplyTextWatermark(options with { Text = new string('X', 65) }),
            "An unchanged or invalid watermark must not add a history entry.");
    }

    private static void TestWatermarkDialog()
    {
        const int width = 420, height = 240;
        var fixture = new EditSession(EditorDocument.CreateWhiteboard(width, height));
        var baseline = fixture.BaseBitmap;
        Color ink = Color.FromRgb(200, 40, 20);
        var canceled = new WatermarkDialog(baseline, ink, fixture.ApplyTextWatermark);
        try
        {
            var children = Descendants(canceled).ToArray();
            children.OfType<TextBox>().Single().Text = "Preview only";
            Require(children.OfType<Button>().Single(b => b.IsCancel).Focusable
                && canceled.AppliedOptions is null && ReferenceEquals(baseline, fixture.BaseBitmap)
                && fixture.HistoryDepth == 0, "The keyboard Cancel path must not apply an edited preview.");
        }
        finally { canceled.Close(); }
        Require(ReferenceEquals(baseline, fixture.BaseBitmap) && fixture.HistoryDepth == 0,
            "Closing a preview without Apply must not change pixels or history.");

        var dialog = new WatermarkDialog(baseline, ink, fixture.ApplyTextWatermark);
        try
        {
            var children = Descendants(dialog).ToArray();
            var text = children.OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "Watermark text");
            var placement = children.OfType<ComboBox>().Single(t => AutomationProperties.GetName(t) == "Placement");
            var color = children.OfType<ComboBox>().Single(t => AutomationProperties.GetName(t) == "Color");
            var opacity = children.OfType<Slider>().Single(t => AutomationProperties.GetName(t) == "Opacity");
            var apply = children.OfType<Button>().Single(t => t.IsDefault);
            var preview = children.OfType<Image>().Single();
            Require(new Control[] { text, placement, color, opacity, apply }.All(c => c.Focusable)
                && KeyboardNavigation.GetIsTabStop(text), "All watermark controls must be keyboard accessible.");
            dialog.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var themeInk = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground;
            Require(children.OfType<Label>().Count(l => ReferenceEquals(l.Foreground, themeInk)) == 4,
                "The settings labels must retain a readable theme foreground.");

            text.Text = "";
            Require(!apply.IsEnabled && preview.Source is null, "Empty text must not apply or show a stale preview.");
            text.Text = "QA";
            color.SelectedIndex = 2;
            opacity.Value = 55;
            var corner = preview.Source as BitmapSource ?? throw new InvalidOperationException("Corner preview missing.");
            Require(HasTintIn(corner, 1, 1) && !HasTintIn(corner, 0, 0),
                "The preview must put the selected corner watermark at bottom right.");
            placement.SelectedIndex = 1;
            var tiles = preview.Source as BitmapSource ?? throw new InvalidOperationException("Tiled preview missing.");
            Require(HasTintIn(tiles, 0, 0) && HasTintIn(tiles, 1, 1)
                && !CutBgra(tiles).SequenceEqual(CutBgra(corner)) && fixture.HistoryDepth == 0,
                "Tiled mode must put the selected tint in different preview areas without editing the base.");
            int events = 0;
            dialog.Applied += () => events++;
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(events == 1 && dialog.AppliedOptions is { Text: "QA", Tiled: true, Opacity: 55, Color: var selected }
                && selected == ink && fixture.HistoryDepth == 1 && HasTintIn(fixture.BaseBitmap, 0, 0)
                && HasTintIn(fixture.BaseBitmap, 1, 1), "The real Apply button must commit the previewed options only once.");
            Require(fixture.Undo() && CutBgra(fixture.BaseBitmap).SequenceEqual(CutBgra(baseline)),
                "One Undo must remove exactly the applied watermark.");
        }
        finally { dialog.Close(); }

        var cap = new CaptureResult(baseline, new RectPx(0, 0, width, height), false, 0, 1);
        var preferences = new Preferences();
        var editor = new EditorWindow(cap, new CaptureMeta("Watermark test"), 1, 0, () => preferences, () => { }, (_, _, _) => { });
        try
        {
            var button = Descendants(editor).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Watermark");
            Require(button.Focusable && KeyboardNavigation.GetIsTabStop(button) &&
                AutomationProperties.GetHelpText(button).Contains("image pixels", StringComparison.Ordinal),
                "The real toolbar must make Watermark discoverable and explain what changes.");
        }
        finally { editor.Close(); }
    }

    private static bool HasTintIn(BitmapSource image, int halfX, int halfY)
    {
        var pixels = CutBgra(image);
        for (int y = 0; y < image.PixelHeight; y++)
            for (int x = 0; x < image.PixelWidth; x++)
            {
                if ((x < image.PixelWidth / 2 ? 0 : 1) != halfX || (y < image.PixelHeight / 2 ? 0 : 1) != halfY) continue;
                int i = (y * image.PixelWidth + x) * 4;
                if (pixels[i + 2] - pixels[i] >= 25) return true;
            }
        return false;
    }
}
