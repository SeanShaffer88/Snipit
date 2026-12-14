using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Snipit.Core;
using WinForms = System.Windows.Forms;
namespace Snipit;

/// <summary>AppHost — lifecycle part. Split from AppHost.cs; a pure move, no behavior change.</summary>
internal sealed partial class AppHost
{
    private void ShowSettings()
    {
        if (_settings is not null) { _settings.Activate(); return; }
        _settings = new SettingsWindow(_prefs.Sanitize(), Apply, msg => Notify("Snipit", msg, null));
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
    }

    private void GivePrintScreenBack()
    {
        _hotkeys.UnregisterPrintScreen();
        try
        {
            if (PrintScreenKey.Restore(_prefs)) SavePrefs();
            Notify("Snipit", "Print Screen is back with Windows. Snipit takes it again next time it starts.", null);
        }
        catch (Exception ex)
        {
            Log.Error("Could not give Print Screen back", ex);
            Notify("Snipit", "Could not change the Print Screen switch. See the log.", null);
        }
    }

    private void HideTrayIcon()
    {
        _tray.Visible = false;
        _prefs.ShowTrayIcon = false;
        SavePrefs();
    }

    private void RestoreTrayIcon()
    {
        _tray.Visible = true;
        if (!_prefs.ShowTrayIcon) { _prefs.ShowTrayIcon = true; SavePrefs(); }
    }

    /// <summary>
    /// Persists the saved preferences. There is nothing left to conflict: the
    /// hotkeys are gone (Print Screen is unconditional and owned by startup/exit),
    /// so a save can no longer fail partway the way the old hotkey registration did
    /// (owner field report, 2026-11-13: a hotkey owned by another program silently
    /// ate every Settings save). Returns null — no warning path remains.
    /// </summary>
    /// <summary>Hands the OCR engine choice to the OCR service. Called at start and on each Settings save.</summary>
    private static void ApplyOcrSettings(Preferences prefs)
    {
        OcrService.RequestedEngine = OcrEngineChoice.Parse(prefs.OcrEngine);
        OcrService.LensTextFolder = prefs.LensTextFolder;
    }

    private string? Apply(Preferences p)
    {
        // The tray can change Quick Mode while the Settings window is open.
        p.QuickMode = _prefs.QuickMode;
        // The annotation chooser can update this preference while Settings is open.
        p.LastCustomAnnotationColor = _prefs.LastCustomAnnotationColor;
        // Sanitize drops a workflow whose name is blank (the name is its key), which would
        // silently throw away the steps the user typed. Give it a name, and make duplicate
        // names distinct, so everything that was entered survives the save.
        if (p.Workflows is { Count: > 0 })
        {
            // The first workflow keeps each name; a later duplicate (or a blank name) gets a
            // free one, so nothing that was typed is dropped on the way to disk.
            int n = 0;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in p.Workflows)
            {
                if (w is null) continue;
                string wanted = (w.Name ?? "").Trim();
                if (wanted.Length > 0 && names.Add(wanted)) { w.Name = wanted; continue; }
                do { wanted = $"Workflow {++n}"; } while (!names.Add(wanted));
                w.Name = wanted;
            }
        }
        _prefs = p.Sanitize();
        _prefs.WorkflowsLocked = false;
        WorkflowTrust.Approve(_prefs, TrustKey.Get());   // the user just reviewed and saved these settings
        ApplyOcrSettings(_prefs);
        _router.Prefs = _prefs;
        SavePrefs();
        return null;
    }

    private void SavePrefs()
    {
        try
        {
            if (!_prefs.WorkflowsLocked) WorkflowTrust.Approve(_prefs, TrustKey.Get());   // while locked the old hash stays, so the file keeps reading as changed
            PrefsStore.Save(AppPaths.PrefsPath, _prefs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Could not save settings", ex); }
    }

    private void Notify(string title, string text, string? path)
    {
        // Tray callbacks arrive on WinForms' thread and command continuations on the pool
        // thread; both WinForms' balloon tip and the field it updates belong to the UI thread.
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || !dispatcher.CheckAccess())
        {
            // Off the UI thread (tray callback, command continuation, scheduler timer):
            // the balloon tip and _lastPath belong to the UI thread.
            dispatcher?.BeginInvoke(new Action(() => Notify(title, text, path)));
            return;
        }
        _lastPath = path ?? _lastPath;
        Log.Info($"{title}: {text}");
        if (!_prefs.ShowToasts || _disposed) return;
        try { _tray.ShowBalloonTip(3000, title, text, WinForms.ToolTipIcon.Info); }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        { Log.Debug("Balloon tip skipped during shutdown: " + ex.Message); }
    }

}
