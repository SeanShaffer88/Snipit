namespace Snipit.Core;

/// <summary>
/// Command-line lookups that cannot be fooled by values: a token that follows a value-taking flag is
/// that flag's value, never a flag of its own (so <c>--out --clean</c> saves to a file named "--clean"
/// instead of wiping settings). Flags are case-insensitive.
/// </summary>
public static class CliArgs
{
    private static readonly HashSet<string> ValueFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--monitor", "--delay", "--out", "--file", "--export", "--run-workflow", "--record", "--interval", "--count",
        "--fps", "--quality", "--size", "--region", "--max-mb", "--at", "--webcam-corner", "--editor-test", "--text-test",
    };

    // Keep the retired corner option in ValueFlags. Scan real slots so a filename
    // cannot trigger rejection or hide a following command.
    public static string? RecordingError(string[] args)
    {
        bool recording = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--webcam", StringComparison.OrdinalIgnoreCase) ||
                args[i].Equals("--webcam-corner", StringComparison.OrdinalIgnoreCase))
                return "This recording option has been removed.";
            if (args[i].Equals("--record", StringComparison.OrdinalIgnoreCase)) recording = true;
            if (TakesValue(args[i])) i++;
        }
        if (!recording) return null;

        // A missing value must never silently broaden a capture or change its destination.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string flag = args[i].ToLowerInvariant();
            switch (flag)
            {
                case "--record" or "--monitor" or "--fps" or "--quality" or "--size" or "--region" or "--max-mb" or "--at" or "--out":
                    if (!seen.Add(flag)) return $"Specify {flag} only once.";
                    if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal))
                        return $"{flag} needs a value.";
                    break;
                case "--mic" or "--no-audio" or "--gif" or RecordingEncoder.SoftwareFlag or "--verbose":
                    break;
                default:
                    return "Unexpected recording argument. Run Snipit.exe --help for usage.";
            }
        }
        return null;
    }

    public static (bool System, bool Mic) RecordingAudio(string[] args)
    {
        bool enabled = !Has(args, "--no-audio") && !Has(args, "--gif");
        return (enabled, enabled && Has(args, "--mic"));
    }

    public static bool TakesValue(string flag) => ValueFlags.Contains(flag);

    /// <summary>Index of the flag as a real flag (not sitting in a value slot), or -1.</summary>
    private static int IndexOf(string[] args, string flag)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].Equals(flag, StringComparison.OrdinalIgnoreCase)) continue;
            if (i > 0 && ValueFlags.Contains(args[i - 1])) continue;
            return i;
        }
        return -1;
    }

    public static bool Has(string[] args, string flag) => IndexOf(args, flag) >= 0;

    /// <summary>The token after the flag; null when the flag is absent, last, or followed by another "--" flag.</summary>
    public static string? Value(string[] args, string flag)
    {
        int i = IndexOf(args, flag);
        if (i < 0 || i + 1 >= args.Length) return null;
        string v = args[i + 1];
        return v.StartsWith("--", StringComparison.Ordinal) ? null : v;
    }
}
