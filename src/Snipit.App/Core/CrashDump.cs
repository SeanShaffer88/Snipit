using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>
/// Writes a local minidump of this process when an unhandled exception is
/// ending it, so a hard crash leaves something diagnosable behind. The dump
/// goes to the log folder, beside run.log, and never leaves the machine —
/// there is no upload code anywhere in the app. Retention follows
/// <see cref="CrashDumpPlan"/> (newest few kept). Never throws: a process
/// that is already dying must not die harder here.
/// </summary>
internal static class CrashDump
{
    public static void WriteLocalDump()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDir);
            string path = Path.Combine(AppPaths.LogDir, CrashDumpPlan.FileName(DateTime.Now));
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                bool ok = NativeMethods.MiniDumpWriteDump(
                    NativeMethods.GetCurrentProcess(),
                    (uint)Environment.ProcessId,
                    file.SafeFileHandle,
                    NativeMethods.MiniDumpNormal | NativeMethods.MiniDumpWithThreadInfo,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (!ok)
                {
                    Log.Error($"Crash dump failed (Win32 error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}).");
                    return;
                }
            }
            Log.Info("Crash dump written: " + path);
            Prune();
        }
        catch (Exception ex)
        {
            try { Log.Error("Crash dump failed", ex); } catch { /* the log is best-effort here too */ }
        }
    }

    private static void Prune()
    {
        foreach (string name in CrashDumpPlan.SelectExpired(Directory.EnumerateFiles(AppPaths.LogDir).Select(Path.GetFileName).OfType<string>()))
            try { File.Delete(Path.Combine(AppPaths.LogDir, name)); }
            catch (IOException) { /* in use or gone: the next crash retries */ }
    }
}
