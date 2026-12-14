using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
using Snipit.Native;
namespace Snipit;

/// <summary>EditorWindow — tools part. Split from EditorWindow.cs; a pure move, no behavior change.</summary>
internal sealed partial class EditorWindow
{
    // ---- tools ---------------------------------------------------------------------------------

    private void SetTool(EditTool tool)
    {
        if (tool == EditTool.Fill && !ContiguousFill.Supports(_session.Width, _session.Height))
        {
            _status.Text = FillSizeNotice;
            return;
        }
        CancelText();
        CancelLive();
        bool leavingFill = _tool == EditTool.Fill && tool != EditTool.Fill;
        _annotation.SetFillMarker(null);
        _tool = tool;
        foreach (var (t, b) in _toolButtons)
        {
            bool sel = t == tool;
            b.FontWeight = sel ? FontWeights.Bold : FontWeights.Normal;
            b.Background = sel ? _chrome.CanvasBg : null;
        }
        _annotation.Cursor = tool == EditTool.None ? Cursors.Arrow : Cursors.Cross;
        if (tool != EditTool.None) { Select(-1); _status.Text = ToolStatus(tool); }
        else if (_selected >= 0 || leavingFill) _status.Text = SelectionStatus();
        if (tool == EditTool.Fill) StartFill();
    }

    private static string ToolStatus(EditTool tool) => tool switch
    {
        EditTool.Arrow => "Arrow: drag from tail to head.",
        EditTool.Line => "Line: drag.",
        EditTool.Rect => "Rectangle: drag.",
        EditTool.Ellipse => "Ellipse: drag.",
        EditTool.Pen => "Pen: drag to draw a freehand stroke.",
        EditTool.Highlight => "Highlight: drag a translucent box.",
        EditTool.Text => "Text: click, type, press Enter (Esc cancels).",
        EditTool.Callout => "Callout: drag from the point of interest to the label, type, and press Enter.",
        EditTool.Step => "Numbered step: click to place the next number.",
        EditTool.Crop => "Crop: drag around the area to keep. Ctrl+Z restores the full image.",
        EditTool.Fill => "Fill: click, or use the arrow keys and press Enter. Esc exits.",
        EditTool.Blur => "Blur: drag a rectangle.",
        EditTool.Pixelate => "Mosaic: drag a rectangle.",
        EditTool.Redact => "Redact: drag a box over sensitive information. This flattens existing annotations. Ctrl+Z restores them.",
        _ => "Pointer: click an annotation to select it, then drag to move or use a handle to resize.",
    };

    private Button BuildAdjustMenu()
    {
        var button = ZoomChip("Adjust", "Resize the open image, save a smaller copy, or change the image colors or orientation.");
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var smallerCopy = new MenuItem { Header = "Save smaller copy..." };
        System.Windows.Automation.AutomationProperties.SetAutomationId(smallerCopy, "SaveSmallerCopy");
        smallerCopy.Click += (_, _) => _ = SaveSmallerCopyAsync();
        var resizeImage = new MenuItem { Header = "Resize image...", ToolTip = "Change the open image dimensions. Annotations stay editable." };
        System.Windows.Automation.AutomationProperties.SetAutomationId(resizeImage, "ResizeImage");
        resizeImage.Click += (_, _) => ResizeCurrentImage();
        menu.Items.Add(resizeImage);
        menu.Items.Add(smallerCopy);
        menu.Items.Add(new Separator());

        void Command(string label, Action apply)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                SetTool(EditTool.None);
                try { apply(); Select(-1); _status.Text = label + " complete. Ctrl+Z restores the previous image."; }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
                {
                    Log.Error("Could not adjust image", ex);
                    _status.Text = "Snipit could not change the image.";
                }
            };
            menu.Items.Add(item);
        }
        void TransformImage(Transform transform) => _session.ApplyImageTransform(image => new TransformedBitmap(image, transform));
        Command("Rotate right", () => TransformImage(new RotateTransform(90)));
        Command("Rotate left", () => TransformImage(new RotateTransform(-90)));
        Command("Flip horizontally", () => TransformImage(new ScaleTransform(-1, 1)));
        Command("Flip vertically", () => TransformImage(new ScaleTransform(1, -1)));
        Command("Grayscale", () => _session.ApplyColorTransform(PixelAdjust.Grayscale));
        Command("Invert colors", () => _session.ApplyColorTransform(pixels =>
        {
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = (byte)(255 - pixels[i]);
                pixels[i + 1] = (byte)(255 - pixels[i + 1]);
                pixels[i + 2] = (byte)(255 - pixels[i + 2]);
            }
        }));
        button.ContextMenu = menu;
        button.Click += (_, _) => menu.IsOpen = true;
        return button;
    }

    private readonly List<(string Hex, RadioButton Swatch)> _annotationColorSwatches = new();

    private Button? _customColorButton;

    private Button CreateCustomColorButton()
    {
        const string tip = "Enter a custom colour for new annotations or the selected annotation.";
        var button = ZoomChip("Custom...", tip, 66);
        System.Windows.Automation.AutomationProperties.SetName(button, "Custom annotation colour");
        System.Windows.Automation.AutomationProperties.SetHelpText(button, tip);
        System.Windows.Automation.AutomationProperties.SetItemStatus(button, $"Current colour: {_color}");
        button.Click += (_, _) => ChooseAnnotationColor(dialog =>
        {
            dialog.Owner = this;
            return dialog.ShowDialog();
        });
        _customColorButton = button;
        return button;
    }

    internal void ChooseAnnotationColor(Func<AnnotationColorDialog, bool?> showDialog)
    {
        string initial = _color;
        if (ColorFormat.TryParseRgbHex(_currentPrefs().LastCustomAnnotationColor, out var remembered))
            initial = ColorFormat.Format("HTML", remembered.R, remembered.G, remembered.B);
        else if (_selected >= 0 && _selected < _session.Shapes.Count &&
            ColorFormat.TryParseHex(_session.Shapes[_selected].Color, out var selectedColor))
            initial = ColorFormat.Format("HTML", selectedColor.R, selectedColor.G, selectedColor.B);

        var dialog = new AnnotationColorDialog(initial);
        if (showDialog(dialog) != true || dialog.CandidateColor is not string hex) return;

        // Keep the usual swatch behavior, including a single undo step for restyling.
        SetColor(hex);
        foreach (var (preset, swatch) in _annotationColorSwatches)
            swatch.IsChecked = preset == hex;
        _status.Text = _selected >= 0
            ? $"Selected annotation colour: {hex}."
            : $"Annotation colour: {hex}.";

        var prefs = _currentPrefs();
        if (prefs.LastCustomAnnotationColor == hex) return;
        prefs.LastCustomAnnotationColor = hex;
        _persist();
    }

    private void SetColor(string hex)
    {
        _color = hex;
        if (_customColorButton is { } custom)
        {
            custom.FontWeight = Palette.Any(preset => preset.Hex == hex) ? FontWeights.Normal : FontWeights.Bold;
            System.Windows.Automation.AutomationProperties.SetItemStatus(custom, $"Current colour: {hex}");
        }
        // Choosing a colour with an annotation selected restyles it, which is what the click means.
        if (_session.Recolor(_selected, hex))
            _status.Text = "Colour applied to the selected annotation.";
    }

    private void ApplyStyleToSelection()
    {
        if (_selected < 0 || _selected >= _session.Shapes.Count) return;
        var shape = _session.Shapes[_selected];
        if (Math.Abs(shape.Width - _width) < 0.001) return;
        _session.Replace(_selected, shape with { Width = _width });
    }

}
