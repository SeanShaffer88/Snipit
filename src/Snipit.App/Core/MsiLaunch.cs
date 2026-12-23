using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Snipit;

/// <summary>Admit a post-MSI tray launch only in a verified ordinary interactive user's install.</summary>
internal static class MsiLaunch
{
    private const int TokenElevation = 20;

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle tokenHandle, int informationClass,
        out int information, int informationLength, out int returnLength);

    internal static bool CanStart()
    {
        try
        {
            // This is defense in depth for the immediate client-side MSI success action.
            // Before AppHost or settings, reject an elevated, service, or headless invocation.
            if (!Environment.UserInteractive) return false;
            using var process = Process.GetCurrentProcess();
            if (process.SessionId == 0) return false;
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.IsSystem || identity.IsAnonymous ||
                new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) ||
                !GetTokenInformation(identity.AccessToken, TokenElevation, out int elevated, sizeof(int), out int bytes) ||
                bytes != sizeof(int) || elevated != 0)
                return false;

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local) || !Path.IsPathFullyQualified(local)) return false;
            string root = Path.Combine(local, "Snipit-Installed");
            string exe = Path.Combine(root, "Snipit.exe");
            // A portable or arbitrary copy must never interpret the installer-only flag as a tray launch.
            if (!IsExpectedPath(Environment.ProcessPath, exe) ||
                !IsExpectedPath(AppContext.BaseDirectory, root) ||
                AppPaths.Portable ||
                (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(exe) & FileAttributes.ReparsePoint) != 0)
                return false;

            using var hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var marker = hive.OpenSubKey(@"Software\Snipit\WindowsInstaller");
            return marker?.GetValue("AppFiles") is int installed && installed == 1;
        }
        catch (Exception)
        {
            // Startup is optional; uncertain privilege, path, or registration evidence is a no-op,
            // not a failed installer and not a reason to touch settings or log files.
            return false;
        }
    }

    internal static bool IsExpectedPath(string? observed, string expected) =>
        !string.IsNullOrWhiteSpace(observed) && Path.IsPathFullyQualified(observed) &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(observed)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(expected)), StringComparison.OrdinalIgnoreCase);
}
