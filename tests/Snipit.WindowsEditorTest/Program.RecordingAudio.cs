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
        using (var stage = new RecordingOutput(outputPath, gif: false))
        {
            stage.Stream.Dispose();
            await ScreenRecorder.RenderAudioMuxAsync(ffmpeg, videoPath, wavPath, stage.ScratchPath, first.OriginalDuration);
            Require(!File.Exists(outputPath), "The final path must remain absent before publication.");
            stage.Publish(1);
        }
        Require(new FileInfo(outputPath).Length > 0, "Synthetic mux did not produce a separate output.");
        string invalidAudio = Path.Combine(folder, "invalid.wav"), failedPath = Path.Combine(folder, "failed.mp4");
        File.WriteAllBytes(invalidAudio, [0, 1, 2, 3]);
        string failedScratch;
        bool failed = false;
        using (var stage = new RecordingOutput(failedPath, gif: false))
        {
            failedScratch = stage.ScratchPath;
            stage.Stream.Dispose();
            try { await ScreenRecorder.RenderAudioMuxAsync(ffmpeg, videoPath, invalidAudio, failedScratch, first.OriginalDuration); }
            catch (InvalidOperationException) { failed = true; }
        }
        Require(failed && !File.Exists(failedPath) && !File.Exists(failedScratch), "Failed mux must not publish or leave its partial.");
        string collision = Path.Combine(folder, "nonempty.mp4");
        File.WriteAllBytes(collision, [5, 6, 7]);
        bool refused = false;
        try { await ScreenRecorder.RenderAudioMuxAsync(ffmpeg, videoPath, wavPath, collision, first.OriginalDuration); }
        catch (InvalidDataException) { refused = true; }
        Require(refused && File.ReadAllBytes(collision).SequenceEqual(new byte[] { 5, 6, 7 }), "Nonempty mux scratch must never be overwritten.");
        Console.WriteLine("Synthetic audio mux rendered, failure cleaned, nonempty destination refused; independently decode the 440/660 Hz signal and compare video packets.");
    }
}
