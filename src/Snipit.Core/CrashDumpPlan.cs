using System.Globalization;

namespace Snipit.Core;

/// <summary>
/// Naming and retention for the local crash dumps the app writes when it goes
/// down (see the app layer's CrashDump). A dump stays on the user's machine,
/// beside the log, under the log folder; it is never sent anywhere. Only the
/// newest few are kept so a crash loop cannot fill the disk.
/// </summary>
public static class CrashDumpPlan
{
    /// <summary>How many dumps are kept; older ones are deleted when a new one is written.</summary>
    public const int KeepNewest = 3;

    public const string FilePrefix = "crash-";
    public const string FileExtension = ".dmp";

    /// <summary>The dump file name for a crash at <paramref name="when"/>; names sort chronologically.</summary>
    public static string FileName(DateTime when) =>
        FilePrefix + when.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + FileExtension;

    /// <summary>True for a file name this plan owns (a crash dump, not a log or anything else).</summary>
    public static bool IsDumpName(string name) =>
        name.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase)
        && name.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// From a folder's file names, the dumps to delete so only the newest
    /// <see cref="KeepNewest"/> stay. Non-dump names are ignored.
    /// </summary>
    public static List<string> SelectExpired(IEnumerable<string> names)
    {
        var dumps = names.Where(IsDumpName)
            .OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return dumps.Skip(KeepNewest).ToList();
    }
}
