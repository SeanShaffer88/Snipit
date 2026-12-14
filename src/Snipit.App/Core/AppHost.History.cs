using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;
using WinForms = System.Windows.Forms;
namespace Snipit;

/// <summary>AppHost — history part. Split from AppHost.cs; a pure move, no behavior change.</summary>
internal sealed partial class AppHost
{
    private CaptureLibraryWindow? _captureLibrary;

    private void RebuildHistory()
    {
        if (_historyItem is null) return;
        _historyItem.DropDownItems.Clear();
        IReadOnlyList<LibraryEntry> files = [];
        try { files = CaptureLibrary.Local().List(Exporter.OutputFolder(_prefs)); }
        catch (Exception ex) { Log.Warn("History scan failed: " + ex.Message); }
        if (files.Count == 0)
            _historyItem.DropDownItems.Add(new WinForms.ToolStripMenuItem("No captures yet") { Enabled = false });
        foreach (var f in files.Take(10))
        {
            var item = new WinForms.ToolStripMenuItem($"{f.DisplayName} · {f.SavedAt.ToLocalTime():HH:mm}") { ToolTipText = f.Path };
            item.Click += (_, _) => OpenHistoryFile(f);
            _historyItem.DropDownItems.Add(item);
        }
        _historyItem.DropDownItems.Add(new WinForms.ToolStripSeparator());
        var library = new WinForms.ToolStripMenuItem("Browse all captures…");
        library.Click += (_, _) => ShowCaptureLibrary();
        _historyItem.DropDownItems.Add(library);
    }

    private void ShowCaptureLibrary()
    {
        if (_captureLibrary is not null) { _captureLibrary.Activate(); return; }
        var window = new CaptureLibraryWindow(CaptureLibrary.Local(), Exporter.OutputFolder(_prefs), OpenHistoryFile,
            () => _commands.Run(CommandIds.LibraryOpenOutput));
        _captureLibrary = window;
        window.Closed += (_, _) => _captureLibrary = null;
        window.Show();
    }

    private void OpenHistoryFile(LibraryEntry entry)
    {
        string path = entry.Path;
        if (entry.Kind == LibraryKind.Frames)
        {
            if (Directory.Exists(path)) OpenFolder(path);
            else Notify("Snipit", "That folder is no longer available.", null);
            return;
        }
        if (entry.Kind is LibraryKind.Recording or LibraryKind.Pdf)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".mp4" or ".gif" or ".apng" or ".pdf") || !File.Exists(path))
            {
                Notify("Snipit", "That file is no longer available.", null);
                return;
            }
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Notify("Snipit", "Could not open that capture: " + ex.Message, null); }
            return;
        }
        OpenEditorImage(path, "History");
    }

    private void OpenWhiteboard()
    {
        var image = EditorDocument.CreateWhiteboard();
        var rect = new RectPx(0, 0, image.PixelWidth, image.PixelHeight);
        var cap = new CaptureResult(image, rect, false, rect.Width * (double)rect.Height / 1_000_000, 1);
        var window = new EditorWindow(cap, new CaptureMeta("Whiteboard"), 1, 0, () => _prefs, SavePrefs, Notify)
        { Title = "Snipit Whiteboard" };
        window.Show();
        window.Activate();
    }

    private void OpenImage()
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open image or project in Snipit",
            Filter = "Images and Snipit projects|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.snipit",
        };
        if (picker.ShowDialog() == true)
            OpenEditorImage(picker.FileName, "Opened image");
    }

    private void CombineImagesToPdf()
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Combine images into a PDF",
            Filter = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.tga",
            Multiselect = true,
        };
        if (picker.ShowDialog() != true || picker.FileNames.Length == 0) return;
        try
        {
            var pages = new List<PdfWriter.Page>();
            foreach (string file in picker.FileNames)
            {
                try
                {
                    var img = LoadImage(file);
                    pages.Add(Exporter.ToPdfPage(img));
                }
                catch (Exception ex)
                {
                    Log.Warn($"Skipped {Path.GetFileName(file)}: {ex.Message}");
                }
            }
            if (pages.Count == 0)
            {
                Notify("Snipit", "None of the chosen images could be read.", null);
                return;
            }
            string path = Exporter.SavePdf(pages, _prefs, "Snipit images");
            Notify("PDF created", $"{pages.Count} image(s) in {path}", path);
        }
        catch (Exception ex)
        {
            Notify("PDF failed", ex.Message, null);
            Log.Warn("Batch PDF failed: " + ex.Message);
        }
    }

    private static BitmapImage LoadImage(string path)
    {
        var img = new BitmapImage();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = fs;
            img.EndInit();
        }
        img.Freeze();
        return img;
    }

    internal void OpenEditorImage(string path, string mode)
    {
        try
        {
            var project = Path.GetExtension(path).Equals(EditorDocument.Extension, StringComparison.OrdinalIgnoreCase)
                ? EditorDocument.Open(path) : null;
            var img = project?.Image ?? LoadImage(path);
            var cap = new CaptureResult(img, new RectPx(0, 0, img.PixelWidth, img.PixelHeight), false,
                img.PixelWidth * (double)img.PixelHeight / 1_000_000, 1);
            var win = new EditorWindow(cap, new CaptureMeta(project is null ? mode : "Editable project"), 1, 0,
                () => _prefs, SavePrefs, Notify, project, project is null ? null : path);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            Log.Error("Could not open " + path, ex);
            Notify("Snipit", "Could not open the file: " + ex.Message, null);
        }
    }

    private void OpenLastFolder()
    {
        if (_lastPath is null) return;
        if (File.Exists(_lastPath)) Process.Start("explorer.exe", $"/select,\"{_lastPath}\"");
        else OpenFolder(Exporter.OutputFolder(_prefs));
    }

    private static void OpenFolder(string dir)
    {
        try { Directory.CreateDirectory(dir); Process.Start("explorer.exe", $"\"{dir}\""); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Could not open " + dir + ": " + ex.Message); }
    }

}
