using Microsoft.Win32;
using Snipit.Core;

namespace Snipit;

/// <summary>The precise current-user installation marker written by the MSI component.</summary>
internal static class MsiInstallIdentity
{
    internal static string? Executable()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) return null;
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        using var marker = hive.OpenSubKey(@"Software\Snipit\WindowsInstaller");
        return InstalledCopyPaths.MsiExecutable(Environment.ProcessPath, AppContext.BaseDirectory, local,
            marker?.GetValue("AppFiles", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
    }
}
