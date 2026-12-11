using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    internal static void StillSchedule()
    {
        Area("Scheduled still deadlines");
        var now = new DateTimeOffset(2026, 1, 9, 10, 14, 20, TimeSpan.Zero);
        var replay = new StillDeadline(now, TimeSpan.FromSeconds(5));

        Check(replay.DueUtc == now.AddSeconds(5), "shows the exact local deadline from the armed time");
        Check(replay.Evaluate(now.AddSeconds(4), TimeSpan.FromSeconds(4)) == StillDeadlineState.Waiting,
            "never fires from an early dispatcher tick");
        Check(replay.Evaluate(now.AddSeconds(5), TimeSpan.FromSeconds(5)) == StillDeadlineState.Due,
            "fires on time");
        Check(replay.Evaluate(now.AddMilliseconds(5600), TimeSpan.FromMilliseconds(5550)) == StillDeadlineState.Due,
            "allows a short dispatcher delay");
        Check(replay.Evaluate(now.AddSeconds(10), TimeSpan.FromSeconds(10)) == StillDeadlineState.Missed,
            "does not catch up after a late tick");
        Check(replay.Evaluate(now.AddSeconds(5), TimeSpan.FromSeconds(1)) == StillDeadlineState.Missed,
            "does not capture after resume with divergent wall and monotonic time");
        Check(replay.Evaluate(now.AddSeconds(2), TimeSpan.FromSeconds(7)) == StillDeadlineState.Missed,
            "a backward clock change cannot keep a timer armed");
        Check(replay.Evaluate(now.AddSeconds(-1), TimeSpan.FromSeconds(1)) == StillDeadlineState.Missed,
            "a time before arming can never make it due");
    }
}
