using System.Globalization;

namespace Snipit.Core;

/// <summary>Daily log files ("run-yyyyMMdd.log") older than the retention window may be deleted.</summary>
public static class LogRetention
{
    public const int KeepDays = 30;
    public const string FilePrefix = "run-";
    // Builds before the run.log rename wrote "sharpsnip-yyyyMMdd.log" (the pre-rename
    // product name). Those files expire under the same window, so an upgrade does
    // not leave them behind forever.
    public const string LegacyFilePrefix = "sharpsnip-";

    /// <summary>True only for a Snipit daily log whose date is at least <paramref name="keepDays"/> before <paramref name="today"/>.</summary>
    public static bool IsExpired(string fileName, DateOnly today, int keepDays = KeepDays)
    {
        if (!TryDate(fileName, out var date)) return false;
        return today.DayNumber - date.DayNumber >= keepDays;
    }

    private static bool TryDate(string fileName, out DateOnly date)
    {
        date = default;
        foreach (string prefix in new[] { FilePrefix, LegacyFilePrefix })
        {
            if (!fileName.StartsWith(prefix, StringComparison.Ordinal) || !fileName.EndsWith(".log", StringComparison.Ordinal))
                continue;
            string stamp = fileName[prefix.Length..^4];
            if (DateOnly.TryParseExact(stamp, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                return true;
        }
        return false;
    }
}
