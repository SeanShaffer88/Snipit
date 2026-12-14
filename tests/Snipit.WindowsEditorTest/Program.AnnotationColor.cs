using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Snipit;
using Snipit.Core;

internal static partial class Program
{
    private static void TestRememberedAnnotationColor()
    {
        var folder = Directory.CreateTempSubdirectory("snipit-annotation-prefs-");
        string path = Path.Combine(folder.FullName, "settings.json");
        try
        {
            var originalPrefs = new Preferences();
            var currentPrefs = originalPrefs;
            int writes = 0;
            var fixture = CreateSession();
            var capture = new CaptureResult(fixture.BaseBitmap, new RectPx(0, 0, fixture.Width, fixture.Height), false, 0, 1);
            var project = new EditorDocument.Contents(fixture.BaseBitmap, fixture.Shapes, fixture.NextStep);
            EditorWindow OpenEditor() => new(capture, new CaptureMeta("Remember colour"), 1, 0, () => currentPrefs,
                () => { writes++; PrefsStore.Save(path, currentPrefs); }, (_, _, _) => { }, project);

            static void UseChooser(EditorWindow editor, string expected, string edit, bool? confirm)
            {
                editor.ChooseAnnotationColor(dialog =>
                {
                    // The real chooser and editor logic run offscreen. The CI UI Automation test clicks the modal buttons.
                    try
                    {
                        var input = Descendants(dialog).OfType<TextBox>().Single();
                        Require(input.Text == expected, $"Unexpected chooser seed: expected {expected}, got {input.Text}.");
                        input.Text = edit;
                        return confirm;
                    }
                    finally { dialog.Close(); }
                });
            }

            static RadioButton RedSwatch(EditorWindow editor) => Descendants(editor).OfType<RadioButton>()
                .Single(button => AutomationProperties.GetName(button) == "Red annotation colour");
            static string PaletteStatus(EditorWindow editor) => AutomationProperties.GetItemStatus(Descendants(editor).OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Custom annotation colour"));

            var editor = OpenEditor();
            try
            {
                currentPrefs = originalPrefs.Clone();  // Settings can replace its object without reopening the editor.
                UseChooser(editor, "#E5484D", "#abc", false);
                Require(writes == 0 && !File.Exists(path) && RedSwatch(editor).IsChecked == true,
                    "Cancel before any Apply must not save a preference or change the active swatch.");
                UseChooser(editor, "#E5484D", "#abc", true);
                Require(writes == 1 && originalPrefs.LastCustomAnnotationColor is null &&
                    PrefsStore.ReadOnly(path).LastCustomAnnotationColor == "#AABBCC" &&
                    PaletteStatus(editor) == "Current colour: #AABBCC",
                    "Apply must save the normalized selection immediately to the current settings, and activate it only here.");
            }
            finally { editor.Close(); }

            currentPrefs = PrefsStore.Load(path, out var warning);
            Require(warning is null && currentPrefs.LastCustomAnnotationColor == "#AABBCC",
                "The applied colour must survive reading settings again.");
            var reopened = OpenEditor();
            try
            {
                var undo = Descendants(reopened).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Undo");
                Require(RedSwatch(reopened).IsChecked == true && PaletteStatus(reopened) == "Current colour: #E5484D" && !undo.IsEnabled,
                    "Reopening a project must not apply the remembered colour or edit its annotations.");
                int before = writes;
                byte[] saved = File.ReadAllBytes(path);
                UseChooser(reopened, "#AABBCC", "#234567", null);
                Require(writes == before && File.ReadAllBytes(path).SequenceEqual(saved) &&
                    RedSwatch(reopened).IsChecked == true && PaletteStatus(reopened) == "Current colour: #E5484D" && !undo.IsEnabled,
                    "Reading or dismissing the chooser must not write settings, switch the palette, or change an annotation.");
                UseChooser(reopened, "#AABBCC", "#abc", true);
                Require(writes == before && PaletteStatus(reopened) == "Current colour: #AABBCC" && !undo.IsEnabled,
                    "Applying the already saved value must activate it without an extra settings write or annotation edit.");
            }
            finally { reopened.Close(); }
        }
        finally { folder.Delete(recursive: true); }

        Console.WriteLine("Offscreen annotation colour preferences: Apply, reload, unchanged default, and Cancel passed.");
    }
}
