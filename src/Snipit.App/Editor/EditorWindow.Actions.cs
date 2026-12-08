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

/// <summary>EditorWindow — actions part. Split from EditorWindow.cs; a pure move, no behavior change.</summary>
internal sealed partial class EditorWindow
{
    // ---- actions ---------------------------------------------------------------------------------

    /// <summary>
    /// The image as it would be saved, composed on a worker thread: flattening a 4K capture with
    /// annotations takes long enough to be visible, and the window must keep responding (the
    /// session snapshots its frozen base and shapes, so editing during a save is safe).
    /// </summary>
    private async Task<BitmapSource?> ComposeAsync(string what)
    {
        if (_busyFlattening) { _status.Text = "Still composing the previous " + what + "…"; return null; }
        _busyFlattening = true;
        var (baseImage, shapes, width, height) = _session.Snapshot();
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            _status.Text = $"Composing the {what} at {width} × {height} px…";
            return await Task.Run(() => EditSession.Compose(baseImage, shapes, width, height));
        }
        catch (Exception ex)
        {
            Log.Error("Flattening the annotations failed", ex);
            _status.Text = "Could not compose the " + what + ": " + ex.Message;
            return null;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _busyFlattening = false;
        }
    }

    private void PinCurrent()
    {
        _ = PinAsync();
    }

    private async Task PinAsync()
    {
        if (await ComposeAsync("pin") is not { } image) return;
        try
        {
            new PinWindow(image, "Snipit — pinned").Show();
            _status.Text = "Pinned to the screen. Drag to move, wheel to resize, ✕ or Esc to unpin.";
        }
        catch (Exception ex)
        {
            Log.Error("Pinning failed", ex);
            _status.Text = "Could not pin the capture: " + ex.Message;
        }
    }

    private void OpenExternal()
    {
        if (_savedPath is null) { _ = SaveAsync(); return; }
        OpenInExternalEditor(_savedPath);
    }

    private void OpenInExternalEditor(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_prefs.ExternalEditorPath.Trim()) { Arguments = WorkflowPlan.QuoteArg(path), UseShellExecute = true });
            _status.Text = "Opened in the external editor.";
        }
        catch (Exception ex) { Log.Error("External editor failed", ex); _status.Text = "Could not start the external editor: " + ex.Message; }
    }

    private void Reveal()
    {
        if (_savedPath is not null) { Process.Start("explorer.exe", $"/select,\"{_savedPath}\""); return; }
        _ = SaveAsync();
    }

    private async Task CopyImageAsync()
    {
        if (await ComposeAsync("copy") is not { } image) return;
        // The clipboard needs an STA thread with a message pump: stay on the UI thread.
        _status.Text = ClipboardWriter.SetImage(image) switch
        {
            ImageClipboardResult.ImageAndJpeg => "Copied to clipboard.",
            ImageClipboardResult.ImageOnly => "Image copied. JPEG file paste is unavailable.",
            _ => "Could not copy to the clipboard. Try again.",
        };
    }

    private void Save()
    {
        _ = SaveAsync();
    }

    private async Task SaveAsync()
    {
        if (await ComposeAsync("save") is not { } image) return;
        try
        {
            _savedPath = Exporter.Save(image, _prefs);
            _status.Text = "Saved " + _savedPath;
            _openFolder.Visibility = _copyPath.Visibility = Visibility.Visible;
            _notify("Saved", _savedPath, _savedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Save failed", ex);
            _status.Text = "Save failed: " + ex.Message;
        }
    }

}
