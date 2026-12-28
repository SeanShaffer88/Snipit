namespace Snipit.Core;

/// <summary>Requested audio is best-effort, but absent tracks must be visible to the caller.</summary>
public static class RecordingAudioWarning
{
    public static string? Missing(bool requestSystem, bool requestMic, bool systemAvailable, bool micAvailable)
    {
        bool systemMissing = requestSystem && !systemAvailable;
        bool micMissing = requestMic && !micAvailable;
        if (systemMissing && micMissing) return "System sound and microphone audio are unavailable; the video will have no requested sound.";
        if (systemMissing) return "System sound is unavailable and will be missing from the video.";
        if (micMissing) return "Microphone audio is unavailable and will be missing from the video.";
        return null;
    }
}
