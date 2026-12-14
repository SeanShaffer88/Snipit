namespace Snipit.Core;

/// <summary>Times the cropped MP4's real samples without generating an initial or replacement image.</summary>
public static class CpuRecordingTiming
{
    public static TimeSpan MediaEnd(PauseClock clock, TimeSpan firstSourceFrame, TimeSpan stoppedAt) =>
        clock.MediaTime(stoppedAt > firstSourceFrame ? stoppedAt - firstSourceFrame : TimeSpan.Zero);

    public static TimeSpan FinalFrameDuration(TimeSpan lastFrame, TimeSpan mediaEnd, TimeSpan nominal) =>
        mediaEnd > lastFrame ? mediaEnd - lastFrame : nominal;

    /// <summary>
    /// Only observed pressure counts. A still monitor can legitimately publish
    /// no new frames while its last actual image stays on the display.
    /// </summary>
    public static bool MaterialCaptureLoss(TimeSpan observedDropGap, TimeSpan nominal) =>
        observedDropGap > TimeSpan.FromTicks(Math.Max(TimeSpan.FromMilliseconds(400).Ticks, nominal.Ticks * 4));

    private static TimeSpan PlaybackTolerance(TimeSpan nominal) =>
        TimeSpan.FromTicks(Math.Max(TimeSpan.FromMilliseconds(250).Ticks, nominal.Ticks));

    public static void RequireCoverage(TimeSpan observedDropGap, TimeSpan nominal)
    {
        if (MaterialCaptureLoss(observedDropGap, nominal))
            throw new InvalidDataException("The cropped recording lost too many frames. No file was saved. Try a smaller crop or lower frame rate.");
    }

    public static void RequireRequestedTime(TimeSpan requested, TimeSpan observed, TimeSpan nominal)
    {
        if (observed <= TimeSpan.Zero || (requested > observed && requested - observed > PlaybackTolerance(nominal)))
            throw new InvalidDataException("The cropped recording did not capture the requested time. No file was saved.");
    }

    public static void RequirePlaybackTime(TimeSpan observed, TimeSpan saved, TimeSpan nominal)
    {
        if (observed <= TimeSpan.Zero || saved <= TimeSpan.Zero || (observed - saved).Duration() > PlaybackTolerance(nominal))
            throw new InvalidDataException("The cropped MP4 duration does not match the recorded time. No file was saved.");
    }
}
