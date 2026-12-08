using System.Text.RegularExpressions;

namespace Snipit.Core;

/// <summary>Size limit for one day's log file. Past it the file is moved to ".1" (replacing the older one) and a new file starts.</summary>
public static class LogPolicy
{
    public const long MaxFileBytes = 5L * 1024 * 1024;
    public static bool ShouldRoll(long currentBytes) => currentBytes >= MaxFileBytes;

    /// <summary>What a redacted secret is replaced with in a log line.</summary>
    public const string Redacted = "[redacted]";

    // Credential assignments: password=…, token: …, api-key "…" (quoted or bare value).
    // The middle alternative swallows a "Bearer [redacted]" pair left by the bearer
    // pass, so an Authorization line ends with one marker, not two.
    private static readonly Regex CredentialAssignment = new(
        @"(?i)\b(password|passwd|pwd|api[_-]?key|secret|token|authorization)\b(\s*[:=]\s*)(""(?:[^""]*)""|\S+\s+\[redacted\]|\S+)",
        RegexOptions.Compiled);

    // Bearer / Basic credentials in an Authorization-style fragment.
    private static readonly Regex BearerCredential = new(
        @"(?i)\b(Bearer|Basic)\s+[A-Za-z0-9+/=_.\-]+",
        RegexOptions.Compiled);

    // Prefixed service keys: sk_live_…, ghp_…, xoxb-… and friends.
    private static readonly Regex PrefixedKey = new(
        @"\b(?:sk|pk|rk|ghp|gho|ghu|glpat|xox[baprs])[-_][A-Za-z0-9_\-]{8,}\b",
        RegexOptions.Compiled);

    // Long unbroken tokens shaped like API keys: letters AND digits (a plain long
    // word does not qualify — same shape test as the OCR Redactor's token detector).
    private static readonly Regex TokenShape = new(
        @"\b[A-Za-z0-9_\-]{24,}\b",
        RegexOptions.Compiled);

    /// <summary>
    /// One log line, safe to append: secrets are redacted first (credential
    /// assignments, bearer credentials, prefixed service keys and key-shaped
    /// tokens), then CR/LF become the two-character escapes and other control
    /// chars become spaces, so a message (e.g. an exception's multi-line text)
    /// can never forge extra log lines. Redaction is structural: it happens for
    /// every message, whatever the call site passed.
    /// </summary>
    public static string Sanitize(string? message)
    {
        if (string.IsNullOrEmpty(message)) return "";
        string text = Redact(message);
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c == '\r') sb.Append("\\r");
            else if (c == '\n') sb.Append("\\n");
            else sb.Append(char.IsControl(c) ? ' ' : c);
        }
        return sb.ToString();
    }

    /// <summary>Replaces secret-shaped spans with <see cref="Redacted"/>. Plain text is returned unchanged.</summary>
    public static string Redact(string message)
    {
        string text = BearerCredential.Replace(message, m => m.Groups[1].Value + " " + Redacted);
        text = PrefixedKey.Replace(text, Redacted);
        text = CredentialAssignment.Replace(text, m => m.Groups[1].Value + m.Groups[2].Value + Redacted);
        text = TokenShape.Replace(text, m => IsTokenShape(m.Value) ? Redacted : m.Value);
        return text;
    }

    /// <summary>Key shape: a long unbroken token mixing letters and digits (plain long words do not qualify).</summary>
    private static bool IsTokenShape(string s) => s.Any(char.IsLetter) && s.Any(char.IsDigit);
}
