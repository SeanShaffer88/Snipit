using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Snipit;
using Snipit.Core;
using Windows.Media.Editing;
using Windows.Storage;

internal static partial class Program
{
    private static void TestRecordingAudioContract()
    {
        // These COM signatures return native void** COM interface pointers,
        // not VARIANT*. Verify the exact metadata the CLR marshaller consumes.
        Type device = typeof(WasapiCapture).GetNestedType("IMMDevice", BindingFlags.NonPublic)!;
        Type client = typeof(WasapiCapture).GetNestedType("IAudioClient", BindingFlags.NonPublic)!;
        foreach (var method in new[] { device.GetMethod("Activate")!, client.GetMethod("GetService")! })
        {
            var result = method.GetParameters()[^1];
            Require(result.IsOut && result.ParameterType == typeof(object).MakeByRefType()
                && result.GetCustomAttribute<MarshalAsAttribute>()?.Value == UnmanagedType.IUnknown,
                "Audio COM interface output must explicitly marshal IUnknown**, not a VARIANT.");
        }
        Require(client.GetMethod("Initialize")!.GetParameters()[3].ParameterType == typeof(long),
            "IAudioClient Initialize period must use native 64-bit REFERENCE_TIME.");
        Console.WriteLine("Audio COM interface metadata passed, no audio device opened.");
    }

    // Explicit file-only proof using a supplied synthetic silent video and the
    // exact qualified bundled FFmpeg. Never opens an endpoint, mic or screen.
    // Output is retained for independent decoders; use a fresh portable test copy.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr security);

    private static async Task TestSyntheticAudioMuxAsync(string folder, string silentFixture, string ffmpeg)
    {
        Require(AppPaths.Portable, "The mux fixture must use a portable scratch copy, not the real user profile.");
        if (Directory.Exists(folder) || File.Exists(folder)) throw new IOException("Synthetic mux fixture directory already exists.");
        Directory.CreateDirectory(folder);
        string videoPath = Path.Combine(folder, "silent.mp4"), wavPath = Path.Combine(folder, "tone.wav"), outputPath = Path.Combine(folder, "muxed.mp4");
        File.Copy(silentFixture, videoPath, overwrite: false);
        using (var fs = File.Create(wavPath))
        using (var writer = new WavWriter(fs, 48000, 2))
        {
            // Deliberately shorter than the two-second input video, to verify
            // the mux pads audio rather than truncates any video frame.
            var samples = new short[48000 * 2];
            for (int frame = 0; frame < samples.Length / 2; frame++)
            {
                samples[frame * 2] = (short)Math.Round(1200 * Math.Sin(2 * Math.PI * 440 * frame / 48000));
                samples[frame * 2 + 1] = (short)Math.Round(1200 * Math.Sin(2 * Math.PI * 660 * frame / 48000));
            }
            writer.Write(samples);
        }
        var first = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(videoPath));
        Require(first.EmbeddedAudioTracks.Count == 0, "Synthetic input unexpectedly contains audio.");
        using (var stage = new RecordingOutput(outputPath, gif: false, verifyCopy: true))
        {
            await ScreenRecorder.RenderAudioMuxAsync(ffmpeg, videoPath, wavPath, stage, first.OriginalDuration);
            Require(!File.Exists(outputPath), "The final path must remain absent before publication.");
            stage.Publish(1);
        }
        Require(new FileInfo(outputPath).Length > 0, "Synthetic mux did not produce a separate output.");
        string invalidAudio = Path.Combine(folder, "invalid.wav"), failedPath = Path.Combine(folder, "failed.mp4");
        File.WriteAllBytes(invalidAudio, [0, 1, 2, 3]);
        string failedScratch;
        bool failed = false;
        using (var stage = new RecordingOutput(failedPath, gif: false, verifyCopy: true))
        {
            failedScratch = stage.ScratchPath;
            try { await ScreenRecorder.RenderAudioMuxAsync(ffmpeg, videoPath, invalidAudio, stage, first.OriginalDuration); }
            catch (InvalidOperationException) { failed = true; }
        }
        Require(failed && !File.Exists(failedPath) && !File.Exists(failedScratch), "Failed mux must not publish or leave its partial.");
        // Simulate a foreign zero-byte file and nonempty file at the exact
        // private output pathname. Neither may be opened or deleted by cleanup.
        foreach (byte[] bytes in new[] { Array.Empty<byte>(), new byte[] { 5, 6, 7 } })
        {
            string collision, privateDirectory;
            using (var scratch = new RecordingMuxScratch())
            {
                scratch.RequireAbsent();
                collision = scratch.OutputPath;
                privateDirectory = scratch.DirectoryPath;
                File.WriteAllBytes(collision, bytes);
                bool refused = false;
                try { scratch.RequireAbsent(); }
                catch (IOException) { refused = true; }
                Require(refused && File.ReadAllBytes(collision).SequenceEqual(bytes), "Existing empty/nonempty mux path must be refused intact.");
                // Separately exercise the actual bundled encoder's -n refusal.
                var (exit, errorLog) = await FfmpegExport.RunAsync(ffmpeg, RecordingAudioMuxPlan.Arguments(videoPath, wavPath, collision));
                Require(!RecordingAudioMuxPlan.Completed(exit, errorLog) && errorLog.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                    && File.ReadAllBytes(collision).SequenceEqual(bytes), "Bundled FFmpeg must refuse existing zero/nonzero files, even if exit is zero.");
            }
            Require(File.Exists(collision) && File.ReadAllBytes(collision).SequenceEqual(bytes),
                "Unverified foreign scratch must not be deleted.");
            // Only this test created the known fixture after the guard.
            File.Delete(collision);
            Directory.Delete(privateDirectory);
        }
        string linkedSource = Path.Combine(folder, "linked-source.bin");
        File.WriteAllBytes(linkedSource, [9, 8, 7]);
        string linkedPath, linkedDirectory;
        using (var scratch = new RecordingMuxScratch())
        {
            linkedPath = scratch.OutputPath;
            linkedDirectory = scratch.DirectoryPath;
            Require(CreateHardLinkW(linkedPath, linkedSource, IntPtr.Zero), "Could not create synthetic hardlink for ownership test.");
            bool refused = false;
            try { using var rejected = scratch.OpenCompleted(); }
            catch (IOException) { refused = true; }
            Require(refused, "Multiple links must refuse completed mux admission.");
        }
        Require(File.Exists(linkedPath) && File.ReadAllBytes(linkedSource).SequenceEqual(new byte[] { 9, 8, 7 }),
            "Rejected hardlink and its original must remain intact.");
        File.Delete(linkedPath);
        Directory.Delete(linkedDirectory);
        // Verify the final-directory stage remains held and a nonempty stage
        // is refused without writing to it or starting the encoder.
        using (var stage = new RecordingOutput(Path.Combine(folder, "nonempty.mp4"), gif: false, verifyCopy: true))
        {
            stage.Stream.Write([5, 6, 7]);
            bool exclusive = false;
            try { using var foreign = File.Open(stage.ScratchPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); }
            catch (IOException) { exclusive = true; }
            Require(exclusive, "A competing writer cannot open the still-held stage.");
            bool refused = false;
            try { await ScreenRecorder.RenderAudioMuxAsync(ffmpeg, videoPath, wavPath, stage, first.OriginalDuration); }
            catch (InvalidDataException) { refused = true; }
            stage.Stream.Position = 0;
            var intact = new byte[3];
            stage.Stream.ReadExactly(intact);
            Require(refused && intact.SequenceEqual(new byte[] { 5, 6, 7 }), "Nonempty final-directory stage must remain unchanged.");
        }
        Console.WriteLine("Synthetic audio mux rendered, failure cleaned, nonempty destination refused; independently decode the 440/660 Hz signal and compare video packets.");
    }
}
