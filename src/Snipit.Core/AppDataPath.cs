namespace Snipit.Core;

public static class AppDataPath
{
    /// <summary>Selects the data directory without creating or moving any files.</summary>
    public static string Resolve(string appDirectory, string roamingDirectory)
    {
        // PortableApps.com layout first: the exe sits in <package>\App\Snipit and
        // the package's own Data folder — the one the PA.c installer preserves on
        // upgrade — is the data directory. It must win over a stray "data" folder
        // inside App, which an upgrade replaces. (The package-root launcher copy
        // is covered by the rule below: from there, "data" is that same folder.)
        if (PortableAppsData(appDirectory) is { } pafData) return pafData;

        if (BesideData(appDirectory) is { } portable) return portable;

        // Keep existing settings and any pending Print Screen recovery record together.
        string legacy = Path.Combine(roamingDirectory, "SharpSnip");
        return Directory.Exists(legacy) ? legacy : Path.Combine(roamingDirectory, "Snipit");
    }

    /// <summary>
    /// The package Data folder when <paramref name="appDirectory"/> is the payload
    /// folder of a PortableApps.com package (<c>&lt;package&gt;\App\Snipit</c>),
    /// else null. Pure path logic plus one existence check; creates nothing.
    /// </summary>
    public static string? PortableAppsData(string appDirectory)
    {
        // The runtime caller passes AppContext.BaseDirectory, which always
        // ends with a directory separator. GetDirectoryName on such a path
        // returns the folder itself, not its parent, so the package layout
        // would never match. Trim the trailing separators first.
        string trimmed = appDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? app = Path.GetDirectoryName(trimmed);
        if (app is null || !string.Equals(Path.GetFileName(app), "App", StringComparison.OrdinalIgnoreCase))
            return null;
        string? packageRoot = Path.GetDirectoryName(app);
        if (packageRoot is null) return null;
        string data = Path.Combine(packageRoot, "Data");
        return Directory.Exists(data) ? data : null;
    }

    /// <summary>
    /// True when <see cref="Resolve"/> would pick a portable data directory for
    /// this exe location: a "data" folder beside the exe, or the PortableApps.com
    /// package layout. Portable copies keep every per-user artefact inside the
    /// portable folder instead of the host (see TrustKey).
    /// </summary>
    public static bool IsPortable(string appDirectory) =>
        BesideData(appDirectory) is not null || PortableAppsData(appDirectory) is not null;

    /// <summary>
    /// A data folder beside the exe, under either casing: the PortableApps.com
    /// package folder is "Data", the plain portable folder is "data", and the
    /// two are the same folder on Windows either way. The folder that actually
    /// exists is returned under its own on-disk casing, never a guessed one —
    /// on Windows a guessed "data" would still open the "Data" folder but would
    /// not compare equal to its real path.
    /// </summary>
    private static string? BesideData(string appDirectory)
    {
        if (!Directory.Exists(appDirectory)) return null;
        foreach (string entry in Directory.EnumerateDirectories(appDirectory))
        {
            if (string.Equals(Path.GetFileName(entry), "data", StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return null;
    }
}
