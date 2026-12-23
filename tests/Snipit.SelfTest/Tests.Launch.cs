using Snipit.Core;

namespace Snipit.SelfTest;

// Launch record checks: the line format is pinned and bad inputs clamp to
// zero (the measurement itself happens in the app layer and is Windows-only).
static partial class Tests
{
    internal static void Launch()
    {
        Tests.Area("Launch record: format and clamping");
        Check(LaunchRecord.Format(1234, 45_600_000) == "[launch] startup=1234ms working-set=45.6MB",
            "record line carries startup time and working set");
        Check(LaunchRecord.Format(0, 0) == "[launch] startup=0ms working-set=0.0MB",
            "zero values format cleanly");
        Check(LaunchRecord.Format(-5, -1) == "[launch] startup=0ms working-set=0.0MB",
            "negative inputs clamp to zero");
        Check(LaunchRecord.Format(250, 1_500_000) == "[launch] startup=250ms working-set=1.5MB",
            "working set prints one decimal place");

        Tests.Area("Installed-copy startup identity and command ownership");
        var scratch = Directory.CreateTempSubdirectory("snipit-startup-identity-");
        string local = scratch.FullName;
        string root = Path.Combine(local, "Snipit-Installed");
        string exe = Path.Combine(root, "Snipit.exe");
        string portable = Path.Combine(root, "data");
        string legacy = Path.Combine(local, "Programs Snipit");
        string legacyExe = Path.Combine(legacy, "Snipit.exe");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(exe, "synthetic identity fixture");
            string appDirectory = root + Path.DirectorySeparatorChar;
            Check(InstalledCopyPaths.MsiExecutable(exe, appDirectory, local, 1) == exe,
                "actual MSI path and DWORD marker work without legacy uninstall metadata");
            Check(InstalledCopyPaths.MsiExecutable(exe, appDirectory, local, null) is null, "absent MSI marker refuses");
            Check(InstalledCopyPaths.MsiExecutable(exe, appDirectory, local, "1") is null, "wrong MSI marker type refuses");
            Check(InstalledCopyPaths.MsiExecutable(exe, appDirectory, local, 0) is null, "zero MSI marker refuses");
            Check(InstalledCopyPaths.MsiExecutable(Path.Combine(local, "Other", "Snipit.exe"), appDirectory, local, 1) is null,
                "same-named copied executable cannot register startup");
            Check(InstalledCopyPaths.MsiExecutable(exe, local, local, 1) is null, "wrong app base refuses");
            Directory.CreateDirectory(portable);
            Check(InstalledCopyPaths.MsiExecutable(exe, appDirectory, local, 1) is null, "portable Data overrides installation identity");
            Check(InstalledCopyPaths.LegacyExecutable(exe, appDirectory, root) is null, "legacy registry cannot admit portable Data");
            Directory.Delete(portable);
            Directory.CreateDirectory(legacy);
            File.WriteAllText(legacyExe, "synthetic legacy fixture");
            Check(InstalledCopyPaths.LegacyExecutable(legacyExe, legacy, legacy) == legacyExe, "supported legacy registration stays eligible");
            Check(InstalledCopyPaths.LegacyExecutable(exe, appDirectory, legacy) is null, "foreign legacy path refuses");
            Check(InstalledCopyPaths.LegacyExecutable(legacyExe, legacy, "relative") is null, "relative legacy registry path refuses");
            Check(InstalledCopyPaths.OwnsRunCommand($"\"{exe}\"", exe), "exact quoted installed command owned");
            Check(!InstalledCopyPaths.OwnsRunCommand(exe, exe), "unquoted foreign command not owned");
            Check(!InstalledCopyPaths.OwnsRunCommand($"\"{legacyExe}\"", exe), "different Run target not owned");
            Check(!InstalledCopyPaths.OwnsRunCommand($"\"{exe}\" --verbose", exe), "argument-bearing entry not owned");
            Check(!InstalledCopyPaths.OwnsRunCommand($"\"{exe}{Path.DirectorySeparatorChar}\"", exe), "directory-shaped Run target not owned");
            Check(!InstalledCopyPaths.OwnsRunCommand(1, exe), "non-string Run entry not owned");
            File.Delete(exe);
            Directory.CreateDirectory(exe);
            Check(InstalledCopyPaths.MsiExecutable(exe, appDirectory, local, 1) is null, "executable-shaped directory not admitted");
            Directory.Delete(exe);
        }
        finally
        {
            if (Directory.Exists(portable)) Directory.Delete(portable);
            if (Directory.Exists(exe)) Directory.Delete(exe);
            if (File.Exists(exe)) File.Delete(exe);
            if (File.Exists(legacyExe)) File.Delete(legacyExe);
            if (Directory.Exists(legacy)) Directory.Delete(legacy);
            if (Directory.Exists(root)) Directory.Delete(root);
            scratch.Delete();
        }
    }
}
