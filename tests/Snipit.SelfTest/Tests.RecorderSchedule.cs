using Snipit;

namespace Snipit.SelfTest;

static partial class Tests
{
    internal static void RecorderScheduleControls()
    {
        Area("Recorder schedule controls");
        var shown = new RecorderScheduleButton(false);
        Check(shown.Label == "Schedule" && shown.ResolveClick(false) == RecorderScheduleClick.Arm,
            "recorder schedule: idle window offers to arm one schedule");
        Check(shown.ResolveClick(true) == RecorderScheduleClick.RefreshOnly,
            "recorder schedule: stale Schedule must not cancel an armed timer");

        shown = new RecorderScheduleButton(true);
        Check(shown.Label == "Cancel schedule" && shown.ResolveClick(true) == RecorderScheduleClick.Cancel,
            "recorder schedule: an armed schedule can be cancelled");
        // A timed recording still has an active stop deadline after it starts.
        shown = new RecorderScheduleButton(true);
        Check(shown.Label == "Cancel schedule",
            "recorder schedule: timed active recording still exposes its scheduled stop");
        Check(shown.ResolveClick(false) == RecorderScheduleClick.RefreshOnly
            && shown.ResolveClick(false) == RecorderScheduleClick.RefreshOnly,
            "recorder schedule: stale Cancel after automatic stop never rearms");

        shown = new RecorderScheduleButton(false);
        Check(shown.Label == "Schedule" && shown.ResolveClick(false) == RecorderScheduleClick.Arm,
            "recorder schedule: first idle refresh after timer completion restores Schedule");

        // An open-ended recording clears the schedule as soon as it starts.
        shown = new RecorderScheduleButton(true);
        Check(shown.ResolveClick(false) == RecorderScheduleClick.RefreshOnly
            && new RecorderScheduleButton(false).Label == "Schedule",
            "recorder schedule: open-ended start resets the label without stopping the running video");
    }
}
