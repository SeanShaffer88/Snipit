namespace Snipit.Core;

/// <summary>Capture admission and GIF playback timing for the short window clip.</summary>
public sealed class WindowGifBudget
{
    public const int MaxBytes = 16 * 1024 * 1024;
    public const int MaxSeconds = 10;
    public const int MaxFps = 8;
    private const int MaxHundredths = MaxSeconds * 100;
    // GIF delays are whole hundredths. Round up so playback never exceeds 8 fps.
    private const int MinDelay = (100 + MaxFps - 1) / MaxFps;
    private TimeSpan? _last;
    private int _duration;

    public bool Full => MaxHundredths - _duration < MinDelay;

    public bool CanAccept(TimeSpan timestamp) => !Full && timestamp >= TimeSpan.Zero &&
        timestamp < TimeSpan.FromSeconds(MaxSeconds) &&
        (_last is null || timestamp - _last.Value >= TimeSpan.FromSeconds(1.0 / MaxFps));

    public ushort Admit(TimeSpan timestamp)
    {
        if (!CanAccept(timestamp)) throw new InvalidOperationException("Frame is outside the window GIF budget.");
        int elapsed = _last is null ? MinDelay : (int)Math.Round((timestamp - _last.Value).TotalMilliseconds / 10);
        int delay = Math.Clamp(elapsed, MinDelay, MaxHundredths - _duration);
        _last = timestamp;
        _duration += delay;
        return (ushort)delay;
    }
}
