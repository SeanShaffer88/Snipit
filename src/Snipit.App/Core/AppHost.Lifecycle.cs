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
        _tray.Text = _hotkeys.Session.Delivery switch
        {
            HotkeyDelivery.RegistrationFailed or HotkeyDelivery.TimedOut => "Snipit - shortcut issue (Settings / Hotkeys)",
            HotkeyDelivery.HandedBack => "Snipit - shortcut released (Settings / Hotkeys)",
            _ => "Snipit",
        };
    }

    private void TakePrintScreen()
    {
        if (!_prefs.PrintScreenPriorRecorded)
        {
            _prefs.PrintScreenSnippingPrior = PrintScreenKey.Read() ?? -1;
            _prefs.PrintScreenPriorRecorded = true;
            SavePrefs();
        }
        PrintScreenKey.Write(0);
    }

    private string? RetryHotkey() => ChangeShortcut(_prefs.LauncherHotkey);

    private string? ChangeShortcut(string name)
    {
        var choice = CaptureHotkey.Parse(name);
        bool wasPrintScreen = _prefs.LauncherHotkey == CaptureHotkey.Default;
        bool printing = choice.Name == CaptureHotkey.Default;
        int? error = _hotkeys.Register(choice);
        if (error.HasValue)
        {
            string reason = error == 1409 ? "already registered" : $"unavailable (error {error})";
            return $"{choice.Name} is {reason}. Kept the previous shortcut choice. Use tray Capture or select another shortcut.";
        }
        try
        {
            if (printing && (!_prefs.PrintScreenPriorRecorded || !wasPrintScreen)) TakePrintScreen();
            else if (!printing && PrintScreenKey.Restore(_prefs)) SavePrefs();
        }
        catch (Exception ex)
        {
            Log.Error("Could not reconcile the Print Screen override", ex);
            return "The shortcut registered, but Snipit could not update its existing Windows Print Screen override. See the log.";
        }
        return null;
    }

    private void GivePrintScreenBack()
    {
        // An alternate shortcut does not own Print Screen, and stays active.
        if (_hotkeys.Session.Choice.Name == CaptureHotkey.Default && !_hotkeys.Release())
        {
            Notify("Snipit", "Could not release Print Screen. Exit Snipit to release its shortcut.", null);
            return;
        }
        try
        {
            if (PrintScreenKey.Restore(_prefs)) SavePrefs();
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
        SavePrefs();
        return shortcutWarning;
    }

    private void SavePrefs()
    {
        try
        {
            if (!_prefs.WorkflowsLocked) WorkflowTrust.Approve(_prefs, TrustKey.Get());   // while locked the old hash stays, so the file keeps reading as changed
            AppPaths.SavePreferences(_prefs);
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
