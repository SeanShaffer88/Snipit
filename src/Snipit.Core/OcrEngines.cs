namespace Snipit.Core;

/// <summary>The OCR engine the user picks in Settings.</summary>
public enum OcrEngineKind
{
    /// <summary>The OCR engine that ships inside Windows. It is the default.</summary>
    WindowsOcr,

    /// <summary>The optional LensText engine. It loads from a user-placed folder. It is never required.</summary>
    LensText,
}

/// <summary>The stored name, the display name, and the parse rule for the engine choice.</summary>
public static class OcrEngineChoice
{
    public const string WindowsName = "WindowsOcr";
    public const string LensTextName = "LensText";

    /// <summary>Parses a stored value. An unknown value gives the default, Windows OCR.</summary>
    public static OcrEngineKind Parse(string? stored) =>
        string.Equals(stored, LensTextName, StringComparison.OrdinalIgnoreCase)
            ? OcrEngineKind.LensText
            : OcrEngineKind.WindowsOcr;

    /// <summary>The value stored in the settings file.</summary>
    public static string Name(OcrEngineKind kind) =>
        kind == OcrEngineKind.LensText ? LensTextName : WindowsName;

    /// <summary>The name shown to the user. A capture report always uses this name.</summary>
    public static string Display(OcrEngineKind kind) =>
        kind == OcrEngineKind.LensText ? "LensText" : "Windows OCR";
}

/// <summary>One engine read: the words, or the reason the read failed.</summary>
/// <param name="Words">The words in the image pixel space. Null means the read failed.</param>
/// <param name="Error">The reason the read failed. Null means the read worked.</param>
public sealed record OcrAttempt(IReadOnlyList<OcrWord>? Words, string? Error)
{
    public static OcrAttempt Ok(IReadOnlyList<OcrWord> words) => new(words, null);
    public static OcrAttempt Fail(string error) => new(null, error);
    public bool Worked => Words is not null;
}

/// <summary>
/// The result of one routed read: which engine ran, which engine the user
/// asked for, and if the read fell back to Windows OCR.
/// </summary>
/// <param name="Attempt">The read that produced the final answer.</param>
/// <param name="Requested">The engine the user picked.</param>
/// <param name="Used">The engine that read the capture. Null when both engines failed.</param>
/// <param name="LensTextError">Why LensText failed. Null when LensText was not tried or it worked.</param>
public sealed record OcrOutcome(OcrAttempt Attempt, OcrEngineKind Requested, OcrEngineKind? Used, string? LensTextError)
{
    /// <summary>True when LensText was asked for, LensText failed, and Windows OCR read the capture.</summary>
    public bool FellBack => Requested == OcrEngineKind.LensText && Used == OcrEngineKind.WindowsOcr;
}

/// <summary>
/// The routing rule for one read. Windows OCR is direct. LensText is tried
/// first when it is picked. A LensText failure never loses the capture:
/// Windows OCR reads the capture, and the outcome records the fallback.
/// An engine delegate that throws counts as a failed read, not a crash.
/// </summary>
public static class OcrRouter
{
    public static async Task<OcrOutcome> RouteAsync(
        OcrEngineKind requested,
        Func<Task<OcrAttempt>> lensText,
        Func<Task<OcrAttempt>> windowsOcr)
    {
        ArgumentNullException.ThrowIfNull(lensText);
        ArgumentNullException.ThrowIfNull(windowsOcr);

        if (requested == OcrEngineKind.WindowsOcr)
        {
            var direct = await Safe(windowsOcr);
            return new OcrOutcome(direct, requested,
                direct.Worked ? OcrEngineKind.WindowsOcr : null, null);
        }

        var lens = await Safe(lensText);
        if (lens.Worked)
            return new OcrOutcome(lens, requested, OcrEngineKind.LensText, null);

        var fallback = await Safe(windowsOcr);
        return new OcrOutcome(fallback, requested,
            fallback.Worked ? OcrEngineKind.WindowsOcr : null,
            lens.Error ?? "LensText did not start.");
    }

    private static async Task<OcrAttempt> Safe(Func<Task<OcrAttempt>> run)
    {
        try { return await run(); }
        catch (Exception ex) { return OcrAttempt.Fail(ex.Message); }
    }
}

/// <summary>
/// The user-visible text for one read. The text always names the engine
/// that read the capture. The fallback text says that LensText failed.
/// The text is short. It uses simple words.
/// </summary>
public static class OcrNotice
{
    /// <summary>The exact fallback text. Tests pin this text.</summary>
    public const string LensTextFallbackText = "LensText failed. Windows OCR read this capture.";

    /// <summary>The status line for a finished read.</summary>
    public static string ForOutcome(OcrOutcome outcome)
    {
        if (outcome.FellBack) return LensTextFallbackText;
        if (outcome.Used is { } used) return OcrEngineChoice.Display(used) + " read this capture.";
        return outcome.Attempt.Error ?? "No OCR engine could read this capture.";
    }

    /// <summary>The status line for a read that only reports an engine and a success flag.</summary>
    public static string ForEngine(OcrEngineKind used) =>
        OcrEngineChoice.Display(used) + " read this capture.";
}

/// <summary>
/// Where Snipit looks for the LensText DLL, in order: the bundled
/// <c>lenstext</c> folder beside the program, the folder the user set in
/// Settings, then the program folder. The model folder is the
/// <c>tessdata</c> folder beside the DLL.
/// </summary>
public static class LensTextPaths
{
    public const string DllName = "lenstext.dll";
    public const string BundleFolderName = "lenstext";
    public const string ModelFolderName = "tessdata";

    /// <summary>The candidate DLL paths, in search order. Empty entries are dropped.</summary>
    public static IReadOnlyList<string> DllCandidates(string programFolder, string? userFolder)
    {
        var list = new List<string>();
        void Add(string path) { if (!list.Contains(path, StringComparer.OrdinalIgnoreCase)) list.Add(path); }
        if (!string.IsNullOrWhiteSpace(programFolder))
        {
            Add(Path.Combine(programFolder, BundleFolderName, DllName));
        }
        if (!string.IsNullOrWhiteSpace(userFolder))
        {
            Add(Path.Combine(userFolder.Trim(), DllName));
            Add(Path.Combine(userFolder.Trim(), BundleFolderName, DllName));
        }
        if (!string.IsNullOrWhiteSpace(programFolder))
        {
            Add(Path.Combine(programFolder, DllName));
        }
        return list;
    }

    /// <summary>The first candidate that exists, or null. The existence test is a parameter, so the rule is testable.</summary>
    public static string? ResolveDll(IReadOnlyList<string> candidates, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(exists);
        foreach (string path in candidates)
            if (exists(path)) return path;
        return null;
    }

    /// <summary>The model folder for a DLL path: the <c>tessdata</c> folder beside the DLL.</summary>
    public static string ModelDirFor(string dllPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dllPath))!, ModelFolderName);

    /// <summary>True when the model folder holds at least one language file.</summary>
    public static bool ModelPresent(string modelDir, Func<string, bool> directoryExists, Func<string, string[]> listFiles)
    {
        if (!directoryExists(modelDir)) return false;
        foreach (string file in listFiles(modelDir))
            if (file.EndsWith(".traineddata", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
