namespace Snipit.Core;

/// <summary>Capture delay presets: 0 → 3 → 5 → 10 → 30 → 0 seconds.</summary>
public static class DelayCycle
{
    public static readonly IReadOnlyList<int> Steps = new[] { 0, 3, 5, 10, 30 };

    public static int Next(int current)
    {
        int idx = Steps.ToList().IndexOf(current);
        return Steps[(idx + 1) % Steps.Count];
    }

    public static int Sanitize(int value) => Steps.Contains(value) ? value : 0;

    /// <summary>A menu always needs time to open. Invalid and disabled settings use five seconds for this capture only.</summary>
    public static int ForMenu(int configuredSeconds)
    {
        int delay = Sanitize(configuredSeconds);
        return delay > 0 ? delay : 5;
    }
}
