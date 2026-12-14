using System.IO;

namespace Snipit;

internal sealed partial class EditorWindow
{
    private void ResizeCurrentImage()
    {
        try
        {
            var dialog = new CanvasResizeDialog(_session.Width, _session.Height) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.ChosenSize is not { } size) return;
            if (!_session.ApplyCanvasResize(size.Width, size.Height)) return;

            SetTool(EditTool.None);
            Select(-1);
            _status.Text = $"Resized to {size.Width} x {size.Height} pixels. Ctrl+Z restores the previous image.";
        }
        catch (InvalidDataException ex)
        {
            Log.Error("Resize could not preserve project annotations", ex);
            _status.Text = "Image not resized. One or more annotations would be outside the project limits.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException or OutOfMemoryException)
        {
            Log.Error("Resize failed", ex);
            _status.Text = "Could not resize the image.";
        }
    }
}
