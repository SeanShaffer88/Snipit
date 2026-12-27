using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using System.Windows.Controls;
using Snipit;
using Snipit.Core;

internal static partial class Program
{
    // Construct the real controls offscreen. Every callback is synthetic; no
    // recorder, WGC, audio, monitor enumeration, or disk output is invoked.
    private static void TestRecordingEncoderControls()
    {
        // Inspect compiled references without opening any devices.
        using var file = System.IO.File.OpenRead(typeof(ScreenRecorder).Assembly.Location);
        using var pe = new System.Reflection.PortableExecutable.PEReader(file);
        var metadata = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        foreach (var handle in metadata.TypeReferences)
        {
            string ns = metadata.GetString(metadata.GetTypeReference(handle).Namespace);
            Require(!ns.StartsWith("Windows.Media.Capture", StringComparison.Ordinal) &&
                ns != "Windows.Devices.Enumeration", "Unexpected capture or device enumeration reference: " + ns);
        }
        var screen = new MonitorInfo(1, new RectPx(0, 0, 1024, 768), 96, true, "synthetic");
        foreach (var preference in new[] { RecordingEncoder.Hardware, RecordingEncoder.Software })
        {
            int starts = 0, stops = 0;
            RecordRequest? submitted = null;
            var prefs = new Preferences { RecordingEncoderName = preference, RecordSystemAudio = false, RecordMic = false, RecordingRegion = [10, 20, 320, 240] };
            var window = new RecorderWindow(new[] { screen }, prefs,
                value => { submitted = value; starts++; return Task.FromResult<string?>(null); },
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
                    Require(req is not null && !req.SystemAudio && !req.Mic,
                        "Changing encoder does not activate audio.");
                }
                var grid = (Grid)window.Content;
                var audio = grid.Children.OfType<CheckBox>().ToArray();
                var mic = audio.Single(box => AutomationProperties.GetAutomationId(box) == "RecorderMicrophone");
                var sound = audio.Single(box => AutomationProperties.GetAutomationId(box) == "RecorderSystemAudio");
                Require(audio.Length == 2 && !mic.IsEnabled && !sound.IsEnabled, "GIF disables both audio choices.");
                format.SelectedItem = RecordingEncoder.FormatFor(preference);
                Require(mic.IsEnabled && sound.IsEnabled, "MP4 restores both audio choices.");
                mic.IsChecked = sound.IsChecked = true;
                var region = grid.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<CheckBox>()).Single();
                region.IsChecked = true;
                Require(prefs.RecordingEncoderName == preference && starts == 0 && stops == 0,
                    "Selecting options neither changes persisted settings nor starts/stops capture.");
                var start = grid.Children.OfType<Button>().Single(button => Equals(button.Content, "Start recording"));
                start.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                var request = submitted;
                Require(starts == 1 && request is { UseRegion: true, Mic: true, SystemAudio: true, Gif: false } &&
                    request.RegionRect == new RectPx(10, 20, 320, 240), "MP4 preserves audio choices and the selected region.");
            }
            finally { window.Close(); }
        }
        TestPendingRecorderStartControls();
    }

    // No native backend runs. Public WPF click routing is tested with a
    // delayed task, the same gate as the host, and a synthetic monitor.
    private static void TestPendingRecorderStartControls()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var screen = new MonitorInfo(1, new RectPx(0, 0, 1024, 768), 96, true, "synthetic");
        var prefs = new Preferences { RecordSystemAudio = false, RecordMic = false };
        var gate = new RecordingStartGate();
        var backend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int starts = 0, persisted = 0, stops = 0;
        async Task<string?> Start(RecordRequest _)
        {
            var ticket = gate.TryBegin(RecordingStartGate.Owner.Manual);
            if (ticket is null) return "Already starting.";
            starts++;
            await backend.Task;
            bool publish = gate.CanPublish(ticket);
            if (publish) persisted++;
            gate.Finish(ticket, cleanupConfirmed: publish);
            return publish ? null : "Recording start cancelled. Restart Snipit before recording again.";
        }
        var window = new RecorderWindow(new[] { screen }, prefs, Start,
            () => { stops++; return Task.CompletedTask; }, _ => { },
            () => (false, null, TimeSpan.Zero, false), (_, _, _) => null, () => { }, () => false,
            () => Task.FromResult<RectPx?>(null), _ => { }, _ => { },
            () => gate.Pending, () => gate.Cancelling || gate.Poisoned, () => gate.Cancel());
        try
        {
            var toggle = ((Grid)window.Content).Children.OfType<Button>().Single(b =>
                AutomationProperties.GetAutomationId(b) == "RecorderToggle");
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(starts == 1 && gate.Pending && toggle.IsEnabled && (string)toggle.Content == "Cancel start",
                "Pending real RecorderWindow control exposes cancellation instead of a second Start.");
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(starts == 1 && stops == 0 && gate.Cancelling && gate.Pending && !toggle.IsEnabled,
                "Cancel start keeps the reservation and never invokes ordinary Stop/output.");
            backend.SetResult();
            var frame = new DispatcherFrame();
            var until = DateTime.UtcNow.AddSeconds(3);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) =>
            {
                if (!gate.Pending || DateTime.UtcNow >= until) frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            // Drain the final ToggleAsync continuation without starting another action.
            dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Require(!gate.Pending && gate.Poisoned && !toggle.IsEnabled && persisted == 0 && starts == 1,
                "Abandoned native-style completion cannot persist settings; further recording requires restart.");
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }
}
