namespace Snipit.Core;

/// <summary>Size limit for one day's log file. Past it the file is moved to ".1" (replacing the older one) and a new file starts.</summary>
public static class LogPolicy
{
    public const long MaxFileBytes = 5L * 1024 * 1024;
    public static bool ShouldRoll(long currentBytes) => currentBytes >= MaxFileBytes;

    /// <summary>One log line, safe to append: CR/LF become the two-character escapes and other control chars become spaces, so a message (e.g. an exception's multi-line text) can never forge extra log lines.</summary>
    public static string Sanitize(string? message)
    {
        if (string.IsNullOrEmpty(message)) return "";
        var sb = new System.Text.StringBuilder(message.Length);
        foreach (char c in message)
        {
            if (c == '\r') sb.Append("\\r");
            else if (c == '\n') sb.Append("\\n");
            else sb.Append(char.IsControl(c) ? ' ' : c);
        }
        return sb.ToString();
    }
}
