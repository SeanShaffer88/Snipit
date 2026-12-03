namespace Snipit.Core;

/// <summary>
/// One actionable failure, typed enough to log, test and surface uniformly. Every module
/// that can fail reports through this shape: <see cref="Module"/> names the owning
/// component, <see cref="Code"/> is a stable machine-readable reason, <see cref="Message"/>
/// is the human summary, <see cref="Detail"/> carries the underlying cause (e.g. an
/// exception message) and <see cref="Hint"/> says what the user can do about it. Nothing
/// here throws; failures are data.
/// </summary>
public sealed record Failure(string Module, string Code, string Message, string? Detail = null, string? Hint = null)
{
    public static Failure Of(string module, string code, string message, Exception? cause = null, string? hint = null) =>
        new(module, code, message, cause?.Message, hint);

    public override string ToString() =>
        Hint is null ? $"[{Module}/{Code}] {Message}" : $"[{Module}/{Code}] {Message} ({Hint})";
}
