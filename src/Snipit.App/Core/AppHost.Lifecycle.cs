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
    private void ShowSettings() => ShowSettings(hotkeys: false);

    private void ShowSettings(bool hotkeys)
    {
        if (_settings is not null)
        {
            if (hotkeys) _settings.ShowHotkeys();
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow(_prefs.Sanitize(), Apply, _hotkeys, RetryHotkey,
            msg => Notify("Snipit", msg, null));
        _settings.Closed += (_, _) => _settings = null;
        if (hotkeys) _settings.ShowHotkeys();
        _settings.Show();
    }

    private void UpdateHotkeyStatus()
    {
        // Persistent tray hint, rather than recurring notifications.
        _tray.Text = _hotkeys.Session.DiagnosticActive ? "Snipit - shortcut test active (Settings / Hotkeys)" :
            _hotkeys.HasIssue ? "Snipit - shortcut issue (Settings / Hotkeys)" : _hotkeys.Session.Delivery switch
        {
            HotkeyDelivery.HandedBack => "Snipit - shortcut released (Settings / Hotkeys)",
            _ => "Snipit",
        };
    }

    private void TakePrintScreen() =>
        PrintScreenRecovery.Prepare(_prefs, PrintScreenKey.Read, PrintScreenKey.Write, TrySavePrefs);

    private string? RetryHotkey() => ChangeShortcut(_prefs.LauncherHotkey, retry: true);

    private string? ChangeShortcut(string name, bool retry = false)
    {
        var choice = CaptureHotkey.Parse(name);
        if (_hotkeys.Session.CleanupId.HasValue) return _hotkeys.Session.Status;
        _hotkeys.SetOverrideWarning(null);
        bool printing = choice.Name == CaptureHotkey.Default;
        bool stagePrintScreen = printing && (_hotkeys.Session.ActiveId is null ||
            _hotkeys.Session.Choice.Name != CaptureHotkey.Default);
        try
        {
            // The original default-startup order also applies to retry and alternate->default.
            // Windows may reserve Print Screen until the saved override is staged.
            if (stagePrintScreen) TakePrintScreen();
        }
        catch (Exception ex)
        {
            Log.Error("Could not prepare the Print Screen override", ex);
            string warning = "Could not prepare Print Screen safely. " + (_hotkeys.Session.ActiveId.HasValue
                ? "The previous shortcut is still registered." : "No capture shortcut is registered. Use tray Capture or select another shortcut.");
            if (!RestorePrintScreenOverride()) warning += " Windows recovery is incomplete; see the log.";
            _hotkeys.SetOverrideWarning(warning);
            return warning;
        }

        int? error = retry ? _hotkeys.Retry(choice) : _hotkeys.Register(choice);
        if (error.HasValue)
        {
            string warning = error == -2 ? _hotkeys.Session.Status :
                $"{choice.Name} is {(error == 1409 ? "already registered" : $"unavailable (error {error})")}. " +
                (_hotkeys.Session.ActiveId.HasValue ? "The previous shortcut is still registered." : "No capture shortcut is registered.") +
                " Use tray Capture or select another shortcut.";
            // A same-choice retry may have released the only default registration.
            // Restore our durable Windows override only when release is confirmed,
            // never while an uncertain default ID might still be owned.
            bool restore = stagePrintScreen || (retry && printing && _hotkeys.Session.ActiveId is null);
            if (restore && !_hotkeys.Session.CleanupId.HasValue && !RestorePrintScreenOverride())
            {
                warning += " Windows recovery is incomplete; see the log.";
                _hotkeys.SetOverrideWarning(warning);
            }
            return warning;
        }
        if (!printing && !RestorePrintScreenOverride())
        {
            const string warning = "The alternate shortcut registered, but Windows Print Screen recovery is incomplete. See the log.";
            _hotkeys.SetOverrideWarning(warning);
            return warning;
        }
        return null;
    }

    private bool RestorePrintScreenOverride()
    {
        try { return !PrintScreenKey.Restore(_prefs) || TrySavePrefs(); }
        catch (Exception ex)
        {
            Log.Error("Could not restore the Print Screen override", ex);
            return false;
        }
    }

    private void GivePrintScreenBack()
    {
        if (_hotkeys.Session.CleanupId.HasValue)
        {
            Notify("Snipit", _hotkeys.Session.Status, null);
            return;
        }
        // An alternate shortcut does not own Print Screen, and stays active.
        if (_hotkeys.Session.Choice.Name == CaptureHotkey.Default && !_hotkeys.Release())
        {
            Notify("Snipit", "Could not release Print Screen. Exit Snipit to release its shortcut.", null);
            return;
        }
        try
        {
            if (!RestorePrintScreenOverride())
            {
                _hotkeys.SetOverrideWarning("Windows Print Screen recovery is incomplete. See the log.");
                return;
            }
            _hotkeys.SetOverrideWarning(null);
            Notify("Snipit", "Print Screen is back with Windows.", null);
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
        string? shortcutWarning = null;
        p.LauncherHotkey = CaptureHotkey.Parse(p.LauncherHotkey).Name;
        if (p.LauncherHotkey != _prefs.LauncherHotkey)
        {
            shortcutWarning = ChangeShortcut(p.LauncherHotkey);
            if (_hotkeys.Session.ActiveId is null || _hotkeys.Session.Choice.Name != p.LauncherHotkey)
                p.LauncherHotkey = _prefs.LauncherHotkey;
        }
        // The tray can hand the key back while Settings is open.
        p.PrintScreenPriorRecorded = _prefs.PrintScreenPriorRecorded;
        p.PrintScreenSnippingPrior = _prefs.PrintScreenSnippingPrior;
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
        if (!TrySavePrefs())
            return (shortcutWarning is null ? "" : shortcutWarning + " ") +
                "Settings could not be saved to disk; changes may not survive restart.";
        return shortcutWarning;
    }

    private void SavePrefs() => TrySavePrefs();

    private bool TrySavePrefs()
    {
        try
        {
            if (!_prefs.WorkflowsLocked) WorkflowTrust.Approve(_prefs, TrustKey.Get());   // while locked the old hash stays, so the file keeps reading as changed
            AppPaths.SavePreferences(_prefs);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Log.Error("Could not save settings", ex); return false; }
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
