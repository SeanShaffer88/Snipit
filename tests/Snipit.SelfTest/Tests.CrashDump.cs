using Snipit.Core;

namespace Snipit.SelfTest;

// Crash dump policy checks: naming, ownership and retention (the dump itself is
// written by the app layer through dbghelp and is Windows-only).
static partial class Tests
{
    internal static void CrashDump()
    {
        Tests.Area("Crash dump plan: naming and retention");
        var when = new DateTime(2026, 12, 8, 5, 30, 7);
        Check(CrashDumpPlan.FileName(when) == "crash-20261208-053007.dmp", "dump name is crash-<yyyyMMdd-HHmmss>.dmp");
        Check(CrashDumpPlan.IsDumpName("crash-20261208-053007.dmp") && CrashDumpPlan.IsDumpName("CRASH-20260101-000000.DMP"), "dump names are recognised, case aside");
        Check(!CrashDumpPlan.IsDumpName("run.log") && !CrashDumpPlan.IsDumpName("crash-notes.txt") && !CrashDumpPlan.IsDumpName("20261208.dmp"), "non-dump names are not owned by the plan");

        var names = new[]
        {
            "crash-20261201-010000.dmp", "crash-20261203-010000.dmp", "crash-20261202-010000.dmp",
            "crash-20261205-010000.dmp", "crash-20261204-010000.dmp", "run.log",
        };
        var expired = CrashDumpPlan.SelectExpired(names);
        Check(expired.Count == 2 && expired.Contains("crash-20261201-010000.dmp") && expired.Contains("crash-20261202-010000.dmp"),
            "retention keeps the newest three dumps and expires the older ones");
        Check(CrashDumpPlan.SelectExpired(new[] { "crash-20261201-010000.dmp", "crash-20261202-010000.dmp" }).Count == 0,
            "fewer dumps than the keep count expires nothing");
        Check(CrashDumpPlan.SelectExpired(Array.Empty<string>()).Count == 0, "no files, nothing expires");
    }
}
