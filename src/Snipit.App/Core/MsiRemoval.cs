using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Snipit.Core;

namespace Snipit;

/// <summary>Fail closed before Windows Installer removes the program. Never terminate an app or purge settings.</summary>
internal static class MsiRemoval
{
    private const int MaxSettingsBytes = 2_000_000;
    private const string Recorded = nameof(Preferences.PrintScreenPriorRecorded);
    private const string Prior = nameof(Preferences.PrintScreenSnippingPrior);
    private const string KeyboardKey = @"Control Panel\Keyboard";
    private const string SwitchName = "PrintScreenKeyForSnippingEnabled";

    internal static (int Exit, string Message) Prepare(string mutexName)
    {
        try
        {
            if (AppPaths.Portable) return (1, "This removal command does not apply to a portable copy.");
            using var gate = new Mutex(false, mutexName);
            bool ownsGate;
            try { ownsGate = gate.WaitOne(0); }
            catch (AbandonedMutexException) { ownsGate = true; }
            if (!ownsGate) return (1, "Close Snipit before you remove it.");
            try
            {
                // The MSI execute process may not share the interactive session's local mutex.
                // A possible second instance is only grounds to stop. Never close or kill it.
                if (AnyOtherCopy("Snipit") || AnyOtherCopy("SharpSnip")) return (1, "Close all Snipit copies before you remove it.");
                bool restored = RestoreRecordedState(AppPaths.PrefsPath, ReadSwitch, PrintScreenKey.Write);
                return (0, restored ? "Print Screen handed back to Windows." : "Nothing to restore.");
            }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            Log.Error("Could not prepare Snipit for standard removal", ex);
            return (1, "Removal stopped. Snipit could not verify or restore the Print Screen setting. See the Snipit log.");
        }
    }

    private static bool AnyOtherCopy(string name)
    {
        var matches = Process.GetProcessesByName(name);
        try { return matches.Any(p => p.Id != Environment.ProcessId && !p.HasExited); }
        finally { foreach (var process in matches) process.Dispose(); }
    }

    private static int? ReadSwitch()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyboardKey);
        return key?.GetValue(SwitchName) switch
        {
            null => null,
            int value when value is 0 or 1 => value,
            _ => throw new InvalidDataException("The Print Screen switch is not a supported DWORD."),
        };
    }

    internal static bool RestoreRecordedState(string path, Func<int?> read, Action<int?> write)
    {
        string priorText;
        try
        {
            // Open directly. File.Exists can hide an access error and mistake it for a clean state.
            using var source = File.OpenRead(path);
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0
                || (info.Directory!.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Refusing to replace linked Snipit settings.");
            if (source.Length > MaxSettingsBytes) throw new InvalidDataException("Snipit settings are too large for removal verification.");
            using var reader = new StreamReader(source, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            priorText = reader.ReadToEnd();
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }

        var settings = JsonNode.Parse(priorText, documentOptions: new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        }) as JsonObject ?? throw new InvalidDataException("Snipit settings are not a JSON object.");
        if (!settings.TryGetPropertyValue(Recorded, out var value)) return false;
        if (value is not JsonValue recorded || !recorded.TryGetValue<bool>(out bool hasRecord))
            throw new InvalidDataException("The Print Screen recovery flag is invalid.");
        if (!hasRecord) return false;
        if (settings[Prior] is not JsonValue original || !original.TryGetValue<int>(out int previous) || previous is < -1 or > 1)
            throw new InvalidDataException("The prior Print Screen value is invalid.");

        settings[Recorded] = false;
        settings[Prior] = -1;
        // Preserve other field values, including fields from future builds.
        string next = settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        int? expected = previous < 0 ? null : previous;
        if (read() != expected)
        {
            write(expected);
            if (read() != expected) throw new IOException("Windows did not restore the recorded Print Screen value.");
        }

        string tmp = path + ".removal-" + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(Encoding.UTF8.GetBytes(next));
                stream.Flush(true);
            }
            if (File.ReadAllText(path) != priorText) throw new IOException("Snipit settings changed during removal.");
            File.Replace(tmp, path, null);
            return true;
        }
        finally { if (created && File.Exists(tmp)) File.Delete(tmp); }
    }
}
