using Snipit.Core;

namespace Snipit.SelfTest;

internal static partial class Tests
{
    public static void RecordingEncoderSelection()
    {
        Check(RecordingEncoder.FormatFor(null) == RecordingEncoder.HardwareFormat, "encoder: missing preference defaults to hardware MP4");
        Check(RecordingEncoder.FormatFor("unknown") == RecordingEncoder.HardwareFormat, "encoder: invalid preference defaults to hardware MP4");
        Check(RecordingEncoder.FormatFor(RecordingEncoder.Software) == RecordingEncoder.SoftwareFormat, "encoder: explicit preference selects software MP4");
        Check(RecordingEncoder.UseSoftware(RecordingEncoder.SoftwareFormat) && !RecordingEncoder.IsGif(RecordingEncoder.SoftwareFormat), "encoder: software route stays MP4");
        Check(!RecordingEncoder.UseSoftware(RecordingEncoder.HardwareFormat) && !RecordingEncoder.IsGif(RecordingEncoder.HardwareFormat), "encoder: hardware route unchanged");
        Check(!RecordingEncoder.UseSoftware(RecordingEncoder.GifFormat) && RecordingEncoder.IsGif(RecordingEncoder.GifFormat), "encoder: GIF is not software MP4");
        Check(!RecordingEncoder.UseSoftware(null) && !RecordingEncoder.IsGif(null), "encoder: no implicit software selection");
        Check(CliArgs.Has(new[] { "--record", "2", "--software-encoder" }, RecordingEncoder.SoftwareFlag), "encoder: explicit CLI flag");
        Check(CliArgs.Has(new[] { "--record", "2", "--SOFTWARE-ENCODER" }, RecordingEncoder.SoftwareFlag), "encoder: case-insensitive CLI flag");
        Check(!CliArgs.Has(new[] { "--record", "2", "--out", "--software-encoder" }, RecordingEncoder.SoftwareFlag), "encoder: flag-like filename is not an encoder request");
        Check(RecordingEncoder.CliError(false, true) is null && RecordingEncoder.CliError(false, false) is null, "encoder: both MP4 modes accepted");
        Check(RecordingEncoder.CliError(true, false) is null && RecordingEncoder.CliError(true, true) is not null, "encoder: GIF/software conflict rejected before capture");
        Check(RecordingEncoder.SuggestSoftware(false, unchecked((int)0xC00D6D60)), "encoder: exact hardware prepare HRESULT yields recovery advice");
        Check(!RecordingEncoder.SuggestSoftware(true, unchecked((int)0xC00D6D60)), "encoder: same software failure never suggests retrying software");
        foreach (int other in new[] { 0, unchecked((int)0xC00D4A44), unchecked((int)0x80070005), unchecked((int)0x80004004) })
            Check(!RecordingEncoder.SuggestSoftware(false, other), "encoder: unrelated HRESULT never yields software advice 0x" + other.ToString("X8"));
        Check(RecordingEncoder.RecoveryMessage.Contains(RecordingEncoder.SoftwareFormat, StringComparison.Ordinal) &&
              RecordingEncoder.RecoveryMessage.Contains(RecordingEncoder.SoftwareFlag, StringComparison.Ordinal), "encoder: error names both explicit recovery routes");
        var root = Directory.CreateTempSubdirectory("snipit-encoder-pref-");
        try
        {
            string path = Path.Combine(root.FullName, "prefs.json");
            File.WriteAllText(path, "{\"ImageFormat\":\"jpg\"}");
            Check(PrefsStore.Load(path, out var oldWarn).RecordingEncoderName == RecordingEncoder.Hardware && oldWarn is null,
                "encoder: older settings preserve hardware default");
            PrefsStore.Save(path, new Preferences { ImageFormat = "jpg", RecordingEncoderName = RecordingEncoder.Software });
            var restored = PrefsStore.Load(path, out var warn);
            Check(restored.RecordingEncoderName == RecordingEncoder.Software && restored.ImageFormat == "jpg" && warn is null,
                "encoder: explicit choice round trip and unrelated preference retained");
            Check(restored.Clone().RecordingEncoderName == RecordingEncoder.Software, "encoder: deep copy retains explicit choice");
            foreach (string invalid in new[] { "null", "7", "true", "[1,2]", "{\"Name\":\"Software\"}", "\"unknown\"" })
            {
                string text = $"{{\"RecordingEncoderName\":{invalid},\"ImageFormat\":\"jpg\"}}";
                File.WriteAllText(path, text);
                var prefs = PrefsStore.Load(path, out var invalidWarn);
                Check(prefs.RecordingEncoderName == RecordingEncoder.Hardware && prefs.ImageFormat == "jpg" && invalidWarn is null && File.ReadAllText(path) == text,
                    "encoder: malformed optional value defaults without rewriting or losing unrelated settings " + invalid);
            }
        }
        finally
        {
            foreach (var file in root.EnumerateFiles()) file.Delete();
            root.Delete();
        }
    }
}
