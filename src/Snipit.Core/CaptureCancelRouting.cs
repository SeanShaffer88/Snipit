namespace Snipit.Core;

/// <summary>Immutable origin captured before a launcher closes. Direct commands have no return target.</summary>
public readonly record struct CaptureLauncherOrigin(string? Style, int X, int Y)
{
    public bool CanReturn => Style is LauncherActions.Radial or LauncherActions.Bar;
}

public enum PickerCancelRoute { End, Toolbox, Origin }

/// <summary>Escape backs out one visible level. A direct tool entered from a launcher returns there;
/// a picker entered through the explicit advanced toolbox returns to that toolbox first.</summary>
public static class CaptureCancelRouting
{
    public static PickerCancelRoute Picker(CaptureLauncherOrigin origin, bool enteredToolbox, bool atToolbox,
        bool specialDirectTool, bool sessionCancelled)
    {
        if (sessionCancelled) return PickerCancelRoute.End;
        if (origin.CanReturn && (!enteredToolbox || atToolbox)) return PickerCancelRoute.Origin;
        return atToolbox || specialDirectTool ? PickerCancelRoute.End : PickerCancelRoute.Toolbox;
    }

    // A local Escape during a countdown is not a whole-session cancellation (Print Screen,
    // watchdog, panic). Returning is allowed only when no capture was made.
    public static bool Countdown(CaptureLauncherOrigin origin, bool sessionCancelled) =>
        origin.CanReturn && !sessionCancelled;
}
