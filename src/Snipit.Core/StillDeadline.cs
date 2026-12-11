namespace Snipit.Core;

public enum StillDeadlineState { Waiting, Due, Missed }

/// <summary>A one-shot deadline that cannot survive a clock jump or a late dispatch.</summary>
public readonly record struct StillDeadline(DateTimeOffset StartedUtc, TimeSpan Delay)
{
    public const int MinSeconds = 5;
    public const int MaxSeconds = 3600;
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    public DateTimeOffset DueUtc => StartedUtc + Delay;

    public StillDeadlineState Evaluate(DateTimeOffset nowUtc, TimeSpan elapsed)
    {
        var wall = nowUtc - StartedUtc;
        if (wall < TimeSpan.Zero || elapsed < TimeSpan.Zero || (wall - elapsed).Duration() > Grace
            || wall > Delay + Grace || elapsed > Delay + Grace)
            return StillDeadlineState.Missed;
        return wall >= Delay && elapsed >= Delay ? StillDeadlineState.Due : StillDeadlineState.Waiting;
    }
}
