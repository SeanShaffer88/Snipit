namespace Snipit.Core;

/// <summary>Portable output path metadata. The absolute path remains readable by older releases.
/// The source is bound to the configured value so manually editing OutputFolder cannot reuse a stale marker.</summary>
public sealed record PortableCaptureOutput(string Source, string Relative, string Root)
{
    public static bool RebaseAndRemember(Preferences prefs, string? dataRoot)
    {
        string original = prefs.OutputFolder;
        var previous = prefs.PortableOutput;
        if (dataRoot is null)
            return false; // installed copies retain their existing behavior

        if (previous is not null && string.Equals(previous.Source, original, StringComparison.OrdinalIgnoreCase)
            && TryRelative(previous.Relative) && Path.IsPathFullyQualified(original)
            && !string.IsNullOrWhiteSpace(previous.Root) && Path.IsPathFullyQualified(previous.Root))
        {
            // A relative marker must match the suffix of the original absolute path, never
            // just contain a syntactically valid path to some unrelated destination.
            try
            {
                string relative = Path.GetRelativePath(Path.GetFullPath(previous.Root), Path.GetFullPath(original));
                if (TryRelative(relative) && string.Equals(relative, previous.Relative, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(previous.Root)),
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataRoot)), StringComparison.OrdinalIgnoreCase))
                    prefs.OutputFolder = Path.GetFullPath(relative, Path.GetFullPath(dataRoot));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
        }

        Remember(prefs, dataRoot);
        return original != prefs.OutputFolder || previous != prefs.PortableOutput;
    }

    /// <summary>Only the configured absolute folder at or under the current Data directory follows the package.
    /// No guesses for legacy paths that were moved before this release; external paths are unchanged.</summary>
    public static void Remember(Preferences prefs, string? dataRoot)
    {
        prefs.PortableOutput = null;
        if (dataRoot is null || !Path.IsPathFullyQualified(prefs.OutputFolder)) return;
        try
        {
            string relative = Path.GetRelativePath(Path.GetFullPath(dataRoot), Path.GetFullPath(prefs.OutputFolder));
            if (TryRelative(relative))
                prefs.PortableOutput = new PortableCaptureOutput(prefs.OutputFolder, relative, Path.GetFullPath(dataRoot));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
    }

    private static bool TryRelative(string? value) =>
        value == "." || (!string.IsNullOrEmpty(value) && !Path.IsPathRooted(value)
            && value.Split('/', '\\').All(part => part.Length > 0 && part is not "." and not ".."
                && !part.EndsWith('.') && !part.EndsWith(' ')
                && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0));
}
