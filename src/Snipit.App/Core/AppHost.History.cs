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
    private static readonly string[] HistoryExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".mp4" };

    /// <summary>Rebuilds the Recent captures submenu from the output folder (timestamp-named stills and recordings, newest first).</summary>
    private void RebuildHistory()
    {
        if (_historyItem is null) return;
        _historyItem.DropDownItems.Clear();
        var files = new List<FileInfo>();
        try
        {
            var dir = new DirectoryInfo(Exporter.OutputFolder(_prefs));
            if (dir.Exists)
                foreach (var f in dir.EnumerateFiles())
                {
                    string n = f.Name;
                    // Auto-named captures are "yyyyMMdd-HHmmss-fff" (OutputNaming.FileName); a
                    // shaped check on the stem finds them whatever the extension, and -2, -3 …
                    // variants (OutputNaming.UniquePath) keep the same stem.
                    string stem = Path.GetFileNameWithoutExtension(n);
                    bool stamped = stem.Length >= 15 && stem[..8].All(char.IsDigit) && stem[8] == '-'
                                   && stem[9..15].All(char.IsDigit);
                    bool ours = n.StartsWith("recording-", StringComparison.OrdinalIgnoreCase) || stamped;
                    if (ours && HistoryExtensions.Contains(f.Extension.ToLowerInvariant())) files.Add(f);
                }
        }
        catch (Exception ex) { Log.Warn("History scan failed: " + ex.Message); }
        files.Sort((a, b) => b.LastWriteTime.CompareTo(a.LastWriteTime));
        if (files.Count == 0)
        {
            _historyItem.DropDownItems.Add(new WinForms.ToolStripMenuItem("No captures yet") { Enabled = false });
            return;
        }
        foreach (var f in files.Take(10))
        {
            string path = f.FullName;
            var item = new WinForms.ToolStripMenuItem($"{f.Name} · {f.LastWriteTime:HH:mm}") { ToolTipText = path };
            item.Click += (_, _) => OpenHistoryFile(path);
            _historyItem.DropDownItems.Add(item);
        }
    }

    private void OpenHistoryFile(string path)
    {
        bool recording = Path.GetFileName(path).StartsWith("recording-", StringComparison.OrdinalIgnoreCase)
                         || path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
        if (recording)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Notify("Snipit", "Could not open that recording: " + ex.Message, null); }
            return;
        }
        OpenEditorImage(path, "History");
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
                _prefs, SavePrefs, Notify, project, project is null ? null : path);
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
