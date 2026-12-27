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
        foreach (string flag in new[] { "--webcam", "--webcam-corner" })
        {
            Check(CliArgs.RecordingError(["--record", "2", flag]) is not null, "removed recording option rejected even without a value: " + flag);
            Check(CliArgs.RecordingError(["--help", flag.ToUpperInvariant(), "TopLeft"]) is not null, "mixed mode and case rejected: " + flag);
            Check(CliArgs.RecordingError(["--out", flag]) is null, "flag-like filename allowed: " + flag);
            Check(CliArgs.RecordingError(["--out", "--webcam-corner", flag]) is not null, "filename cannot hide following option: " + flag);
        }
        Check(!CliArgs.Has(["--webcam-corner", "--clean"], "--clean"), "legacy corner value cannot dispatch an action");
        Check(CliArgs.RecordingError(["--record", "2", "--out", "--webcam-corner", "--region", "0,0,320,220", "--no-audio"]) is not null,
            "flag-like output cannot swallow the recording region");
        foreach (string flag in new[] { "--record", "--monitor", "--fps", "--quality", "--size", "--region", "--max-mb", "--at", "--out" })
        {
            string[] prefix = flag == "--record" ? [] : ["--record", "2"];
            Check(CliArgs.RecordingError([.. prefix, flag]) is not null && CliArgs.RecordingError([.. prefix, flag, " "]) is not null &&
                CliArgs.RecordingError([.. prefix, flag, "--mic"]) is not null, "reject missing, blank and flag-like values for " + flag);
            Check(CliArgs.RecordingError([.. prefix, flag, "1", flag.ToUpperInvariant(), "2"]) is not null, "reject duplicate " + flag);
        }
        Check(CliArgs.RecordingError(["--record", "2", "--unknown"]) is not null &&
            CliArgs.RecordingError(["--record", "2", "stray"]) is not null &&
            CliArgs.RecordingError(["--clean", "--record", "2"]) is not null, "reject stray tokens, unknown switches and competing actions");
        Check(CliArgs.RecordingError(["--verbose", "--RECORD", "2", "--REGION", "0,0,320,220", "--software-encoder", "--out", "clip.mp4"]) is null,
            "mixed-case region and software encoding accepted");
        Check(CliArgs.RecordingAudio(["--mic", "--no-audio"]) == (false, false) &&
            CliArgs.RecordingAudio(["--NO-AUDIO", "--mic"]) == (false, false), "no-audio always mutes both sources");
        Check(CliArgs.RecordingAudio(["--gif", "--mic"]) == (false, false) &&
            CliArgs.RecordingAudio([]) == (true, false) && CliArgs.RecordingAudio(["--mic"]) == (true, true), "GIF stays silent, MP4 mic stays opt-in");
        var root = Directory.CreateTempSubdirectory("snipit-encoder-pref-");
        try
        {
            string path = Path.Combine(root.FullName, "prefs.json");
            File.WriteAllText(path, "{\"ImageFormat\":\"jpg\"}");
            Check(PrefsStore.Load(path, out var oldWarn).RecordingEncoderName == RecordingEncoder.Hardware && oldWarn is null,
                "encoder: older settings preserve hardware default");
            const string legacy = """{"RecordWebcam":true,"WebcamCorner":"TopLeft","WebcamMirrored":false,"WebcamRound":true,"RecordMic":true,"RecordSystemAudio":false,"RecordingFps":24,"RecordingEncoderName":"Software"}""";
            File.WriteAllText(path, legacy);
            var migrated = PrefsStore.Load(path, out var migrationWarning);
            Check(migrationWarning is null && File.ReadAllText(path) == legacy && migrated.RecordMic && !migrated.RecordSystemAudio
                && migrated.RecordingFps == 24 && migrated.RecordingEncoderName == RecordingEncoder.Software,
                "obsolete options ignored without rewriting the original or losing recording settings");
            PrefsStore.Save(path, migrated);
            Check(!File.ReadAllText(path).Contains("Webcam", StringComparison.OrdinalIgnoreCase), "obsolete options omitted on save");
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
