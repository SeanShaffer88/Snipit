namespace Snipit;

internal enum RecorderScheduleClick { Arm, Cancel, RefreshOnly }

/// <summary>The intent displayed on the button. A stale click cannot perform its opposite.</summary>
internal readonly record struct RecorderScheduleButton(bool ShownAsScheduled)
{
    internal string Label => ShownAsScheduled ? "Cancel schedule" : "Schedule";

    internal RecorderScheduleClick ResolveClick(bool liveScheduled) => liveScheduled != ShownAsScheduled
        ? RecorderScheduleClick.RefreshOnly
        : ShownAsScheduled ? RecorderScheduleClick.Cancel : RecorderScheduleClick.Arm;
}
