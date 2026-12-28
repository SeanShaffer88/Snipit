namespace Snipit.Core;

/// <summary>Fixed final-recording mux: preserve the first-pass encoded video and add captured AAC audio.</summary>
public static class RecordingAudioMuxPlan
{
    public static string[] Arguments(string videoPath, string audioPath, string ownedScratchPath)
    {
        string video = Path.GetFullPath(videoPath), audio = Path.GetFullPath(audioPath), scratch = Path.GetFullPath(ownedScratchPath);
        if (string.Equals(video, scratch, StringComparison.OrdinalIgnoreCase)
            || string.Equals(audio, scratch, StringComparison.OrdinalIgnoreCase)
            || string.Equals(video, audio, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Audio mux paths must be distinct.");
        // Video determines the length: pad short audio with silence or trim long audio.
        // Stream copy preserves the already-selected software/hardware video encoder output.
        // Never overwrite even an empty output: FFmpeg writes only inside a private absent path.
        return ["-nostdin", "-hide_banner", "-loglevel", "error", "-n",
            "-i", video, "-i", audio, "-map", "0:v:0", "-map", "1:a:0",
            "-map_metadata", "-1", "-map_chapters", "-1", "-c:v", "copy",
            "-c:a", "aac", "-ar", "48000", "-ac", "2", "-b:a", "128k",
            "-af", "apad", "-shortest", "-movflags", "+faststart", "-f", "mp4", scratch];
    }

    // The bundled FFmpeg can refuse -n with exit 0 and an error message.
    // With -loglevel error, any stderr means the output is not admissible.
    public static bool Completed(int exitCode, string errorLog) =>
        exitCode == 0 && string.IsNullOrWhiteSpace(errorLog);

    public static TimeSpan Timeout(TimeSpan videoDuration) =>
        TimeSpan.FromSeconds(Math.Clamp(30 + Math.Max(0, videoDuration.TotalSeconds) / 2, 30, 900));
}
