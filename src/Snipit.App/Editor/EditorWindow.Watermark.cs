using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

internal sealed partial class EditorWindow
{
    private Button BuildWatermarkButton()
    {
        const string help = "Add a text watermark to the image pixels. Existing annotations stay editable. Ctrl+Z undoes the watermark.";
        var button = ZoomChip("Watermark...", help, 83);
        AutomationProperties.SetName(button, "Watermark");
        AutomationProperties.SetHelpText(button, help);
        button.Click += (_, _) => ShowWatermarkDialog();
        return button;
    }

    private void ShowWatermarkDialog()
    {
        if (!WatermarkBlend.Supports(_session.Width, _session.Height))
        {
            _status.Text = "Watermark needs dimensions from 16 to 16,384 pixels and at most 16 million pixels.";
            return;
        }
        var color = ColorFormat.TryParseRgbHex(_color, out var rgb) ? Color.FromRgb(rgb.R, rgb.G, rgb.B) : Colors.White;
        var dialog = new WatermarkDialog(_session.BaseBitmap, color, _session.ApplyTextWatermark) { Owner = this };
        dialog.Applied += () => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true) return;
        SetTool(EditTool.None);
        _status.Text = "Watermark added to the image. Ctrl+Z removes it.";
    }
}
