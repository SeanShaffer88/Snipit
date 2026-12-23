using System.Security;
using Microsoft.Win32;
using Snipit.Core;

namespace Snipit;

/// <summary>Manages the per-user startup entry shared with the installer.</summary>
internal static class StartAtLogin
{
    private const string InstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Snipit";
    // Deprecated: the key SeanPak's uninstaller wrote, still honoured for installs it made.
    private const string LegacyInstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SeanPak-Snipit";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Snipit";

    public static (bool? Enabled, string? Warning) Read()
    {
        try
        {
            if (InstalledExecutable() is not { } exe) return (null, null);
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            object? current = key?.GetValue(RunName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return (IsOwnedRunValue(key, current, exe), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
        {
            Log.Error("Could not read Windows startup settings", ex);
            return (null, "Could not read Start at login. Check whether Windows allows access to startup settings, then reopen this window.");
        }
    }

    public static string? SetEnabled(bool enabled)
    {
        try
        {
            if (InstalledExecutable() is not { } exe)
                return "Start at login requires an installed copy. Reopen Settings from the installed Snipit.";
            string command = $"\"{exe}\"";
            if (enabled && command.Length > 260)
                return "The Snipit install path is too long for Windows startup. Install Snipit at a shorter path.";
            using var key = enabled ? Registry.CurrentUser.CreateSubKey(RunKey)
                : Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key is null) return null;
            object? current = key.GetValue(RunName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            bool owned = IsOwnedRunValue(key, current, exe);
            if (enabled)
            {
                if (owned) return null;
                if (current is not null)
                    return "A different Windows startup entry uses the name Snipit. Remove that entry before enabling Start at login.";
                key.SetValue(RunName, command, RegistryValueKind.String);
                if (!IsOwnedRunValue(key, key.GetValue(RunName, null, RegistryValueOptions.DoNotExpandEnvironmentNames), exe))
                    return "Windows did not retain the requested Snipit startup entry. Reopen Settings and try again.";
            }
            else if (owned)
            {
                key.DeleteValue(RunName, throwOnMissingValue: false);
                if (IsOwnedRunValue(key, key.GetValue(RunName, null, RegistryValueOptions.DoNotExpandEnvironmentNames), exe))
                    return "Windows still has the Snipit startup entry. Reopen Settings and try again.";
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
        {
            Log.Error("Could not change Windows startup settings", ex);
            return "Could not change Start at login. Check whether Windows allows changes to startup settings and try again.";
        }
    }

    private static bool IsOwnedRunValue(RegistryKey? key, object? value, string exe) =>
        key is not null && InstalledCopyPaths.OwnsRunCommand(value, exe) &&
        key.GetValueKind(RunName) == RegistryValueKind.String;

    private static string? InstalledExecutable()
    {
        if (AppPaths.Portable) return null;
        if (MsiInstallIdentity.Executable() is { } msi) return msi;
        foreach (var keyPath in new[] { InstallKey, LegacyInstallKey })
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            if (InstalledCopyPaths.LegacyExecutable(Environment.ProcessPath, AppContext.BaseDirectory,
                key?.GetValue("InstallLocation", null, RegistryValueOptions.DoNotExpandEnvironmentNames)) is { } exe)
                return exe;
        }
        return null;
    }
}
