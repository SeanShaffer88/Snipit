using System.Windows.Automation;
using System.Windows.Controls;
using Snipit;
using Snipit.Core;

internal static partial class Program
{
    // Construct the real controls offscreen. Every callback is synthetic; no
    // recorder, WGC, camera, audio, monitor enumeration, or disk output is invoked.
    private static void TestRecordingEncoderControls()
    {
        var screen = new MonitorInfo(1, new RectPx(0, 0, 1024, 768), 96, true, "synthetic");
        foreach (var preference in new[] { RecordingEncoder.Hardware, RecordingEncoder.Software })
        {
            int starts = 0, stops = 0;
            var prefs = new Preferences { RecordingEncoderName = preference, RecordSystemAudio = false, RecordMic = false, RecordWebcam = false };
            var window = new RecorderWindow(new[] { screen }, prefs,
                _ => { starts++; return Task.FromResult<string?>(null); },
                () => { stops++; return Task.CompletedTask; }, _ => { },
                () => (false, null, TimeSpan.Zero, false), (_, _, _) => null, () => { }, () => false,
                () => Task.FromResult<RectPx?>(null), _ => { }, _ => { });
            try
            {
                var format = ((Grid)window.Content).Children.OfType<ComboBox>().Single(c =>
                    AutomationProperties.GetAutomationId(c) == "RecorderFormatEncoder");
                Require(AutomationProperties.GetName(format) == "Recording format and encoder", "Encoder selection has an accessible name.");
                Require(format.IsEnabled && format.SelectedItem as string == RecordingEncoder.FormatFor(preference), "Persisted encoder is selected.");
                foreach (var choice in new[] { RecordingEncoder.HardwareFormat, RecordingEncoder.SoftwareFormat, RecordingEncoder.GifFormat })
                {
                    format.SelectedItem = choice;
                    var req = window.BuildRequest(out string? error);
                    Require(req is not null && error is null && req.Gif == RecordingEncoder.IsGif(choice) &&
                        req.SoftwareEncoding == RecordingEncoder.UseSoftware(choice), "Recorder request reflects explicit format/encoder selection.");
                    Require(req is not null && !req.SystemAudio && !req.Mic && !req.Webcam,
                        "Changing encoder does not activate any capture device.");
                }
                Require(prefs.RecordingEncoderName == preference && starts == 0 && stops == 0,
                    "Selecting options neither changes persisted settings nor starts/stops capture.");
            }
            finally { window.Close(); }
        }
    }
}
