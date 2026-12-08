using System.Globalization;

namespace Snipit.Core;

/// <summary>
/// The one-line launch record the app writes to its log when it becomes
/// ready: how long startup took and how much memory the process holds at
/// that moment. These records are the measured baseline the quality notes
/// point at — real numbers from real runs, never estimates. The format
/// lives here so the self-test can pin it; the app layer only measures
/// and logs.
/// </summary>
public static class LaunchRecord
{
    /// <summary>
    /// Formats the record line. Negative inputs clamp to zero: a clock or
    /// counter glitch must not print nonsense into the log.
    /// </summary>
    public static string Format(long startupMs, long workingSetBytes)
    {
        if (startupMs < 0) startupMs = 0;
        if (workingSetBytes < 0) workingSetBytes = 0;
        double mb = workingSetBytes / 1_000_000.0;
        return string.Create(CultureInfo.InvariantCulture, $"[launch] startup={startupMs}ms working-set={mb:0.0}MB");
    }
}
