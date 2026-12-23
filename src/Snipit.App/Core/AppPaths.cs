using Snipit.Core;

namespace Snipit;

/// <summary>Where settings and logs live. A "data" folder next to the exe switches the app to portable mode.</summary>
internal static class AppPaths
{
    public static string DataDir { get; } = AppDataPath.Resolve(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>
    /// True for a portable copy (a data folder beside the exe, or the
    /// PortableApps.com package layout). Portable copies keep every per-user
    /// artefact inside the portable folder: nothing is written to the host
    /// registry or profile (the workflow trust key lives in <see cref="DataDir"/>
    /// instead of HKCU — see TrustKey).
    /// </summary>
    public static bool Portable { get; } = AppDataPath.IsPortable(AppContext.BaseDirectory);

    public static string PrefsPath => Path.Combine(DataDir, "settings.json");
    public static string LogDir => Path.Combine(DataDir, "logs");

    private static string? PortableRoot => Portable ? DataDir : null;

    public static Preferences ReadPreferences()
    {
        var prefs = PrefsStore.ReadOnly(PrefsPath);
        PortableCaptureOutput.RebaseAndRemember(prefs, PortableRoot);
        return prefs;
    }

    public static Preferences LoadPreferences(out string? warning) =>
        LoadPreferences(out warning, out _);

    public static Preferences LoadPreferences(out string? warning, out bool portableChanged)
    {
        var prefs = PrefsStore.Load(PrefsPath, out warning);
        portableChanged = PortableCaptureOutput.RebaseAndRemember(prefs, PortableRoot);
        return prefs;
    }

    public static void SavePreferences(Preferences prefs)
    {
        PortableCaptureOutput.Remember(prefs, PortableRoot);
        PrefsStore.Save(PrefsPath, prefs);
    }
}
