namespace Snipit.Core;

/// <summary>Read-only identity rules for the installed copy that may register startup.</summary>
public static class InstalledCopyPaths
{
    public static string? MsiExecutable(string? processPath, string appDirectory, string localDirectory, object? marker)
    {
        if (marker is not int value || value != 1 || !Path.IsPathFullyQualified(localDirectory)) return null;
        return MatchExecutable(processPath, appDirectory, Path.Combine(localDirectory, "Snipit-Installed"));
    }

    public static string? LegacyExecutable(string? processPath, string appDirectory, object? installLocation) =>
        installLocation is string directory && Path.IsPathFullyQualified(directory)
            ? MatchExecutable(processPath, appDirectory, directory) : null;

    private static string? MatchExecutable(string? processPath, string appDirectory, string directory)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string exe = Path.Combine(root, "Snipit.exe");
        if (!IsExpectedPath(processPath, exe) || !IsExpectedPath(appDirectory, root)) return null;
        // The installer owns the ordinary root and executable, not a junction,
        // symlink, or an executable-shaped directory at the expected name.
        var rootAttributes = File.GetAttributes(root);
        var exeAttributes = File.GetAttributes(exe);
        if ((rootAttributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory
            || (exeAttributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return null;
        if (AppDataPath.IsPortable(appDirectory)) return null;
        return exe.Replace('/', Path.DirectorySeparatorChar);
    }

    /// <summary>Recognize only the exact quoted executable command; never claim an arbitrary command line.</summary>
    public static bool OwnsRunCommand(object? value, string exe)
    {
        if (value is not string { Length: > 2 } command || command[0] != '"' || command[^1] != '"') return false;
        string path = command[1..^1];
        if (!Path.IsPathFullyQualified(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0
            || path.Contains('*') || path.Contains('?') || path.Contains('"')) return false;
        try { return string.Equals(Path.GetFullPath(path), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static bool IsExpectedPath(string? observed, string expected) =>
        !string.IsNullOrWhiteSpace(observed) && Path.IsPathFullyQualified(observed) &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(observed)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(expected)), StringComparison.OrdinalIgnoreCase);
}
