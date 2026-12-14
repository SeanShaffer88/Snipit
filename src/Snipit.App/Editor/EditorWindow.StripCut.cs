using System.Runtime.InteropServices;
using System.Windows.Controls;
using Snipit.Core;

namespace Snipit;

internal sealed partial class EditorWindow
{
    private Button BuildCutStripButton()
    {
        const string help = "Remove a range of rows or columns and join the two sides. Annotations stay editable.";
        var button = ZoomChip("Cut strip...", help, 65);
        System.Windows.Automation.AutomationProperties.SetName(button, "Cut strip");
        System.Windows.Automation.AutomationProperties.SetHelpText(button, help);
        button.Click += (_, _) => CutStrip();
        return button;
    }

    private void CutStrip()
    {
        if (!ImageStripCut.Supports(_session.Width, _session.Height))
        {
            _status.Text = "The image is too large for Cut strip. The limit is 16 million pixels.";
            return;
        }
        if (_session.Width == 1 && _session.Height == 1)
        {
            _status.Text = "The image must keep at least one row and one column.";
            return;
        }

        var dialog = new StripCutDialog(_session.BaseBitmap, (axis, first, last) =>
        {
            try { return _session.ApplyStripCut(axis, first, last); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or COMException or OutOfMemoryException)
            {
                Log.Error("Cut strip failed", ex);
                return StripCutResult.Failed;
            }
        }) { Owner = this };

        if (dialog.ShowDialog() != true || dialog.AppliedSize is not { } size) return;
        SetTool(EditTool.None);
        Select(-1);
        _status.Text = $"Strip removed. Image size: {size.Width} x {size.Height} pixels. Ctrl+Z restores the strip.";
    }
}
