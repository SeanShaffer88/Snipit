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
    }
}
