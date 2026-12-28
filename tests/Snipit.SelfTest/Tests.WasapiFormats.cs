using System.Buffers.Binary;
using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    internal static void WasapiFormats()
    {
        Area("WASAPI mix format");
        byte[] Format(ushort tag, ushort channels, uint rate, ushort bits, ushort extra = 0, Guid? subtype = null, ushort? validBits = null)
        {
            var bytes = new byte[18 + extra];
            ushort align = (ushort)(channels * bits / 8);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0), tag);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), channels);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), rate);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), rate * align);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), align);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), bits);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(16), extra);
            if (extra >= 22)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18), validBits ?? bits);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 3); // stereo front-left/right
                (subtype ?? Guid.Empty).TryWriteBytes(bytes.AsSpan(24, 16));
            }
            return bytes;
        }
        var pcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
        var ieee = new Guid("00000003-0000-0010-8000-00aa00389b71");
        bool Parses(byte[] bytes, int tag, int channels, int rate, int bits) =>
            WasapiMixFormat.TryParse(bytes, out var f) && f == new WasapiMixFormat(tag, channels, rate, bits);
        Check(Parses(Format(1, 2, 48000, 16), 1, 2, 48000, 16), "plain 16-bit PCM stereo");
        Check(Parses(Format(1, 1, 44100, 32), 1, 1, 44100, 32), "plain 32-bit PCM mono");
        Check(Parses(Format(3, 2, 48000, 32), 3, 2, 48000, 32), "plain float32 stereo");
        var extFloat = Format(0xfffe, 2, 48000, 32, 22, ieee);
        Check(extFloat.Length == 40 && WasapiMixFormat.TryGetDescriptorSize(extFloat.AsSpan(0, 18), out int size) && size == 40,
            "standard cbSize 22 produces a 40-byte descriptor");
        Check(Parses(extFloat, 3, 2, 48000, 32), "normal 22-byte extensible float mix format accepted");
        Check(Parses(Format(0xfffe, 2, 48000, 32, 22, pcm, 24), 1, 2, 48000, 32), "24 valid PCM bits in a 32-bit container accepted");
        Check(Parses(Format(0xfffe, 2, 48000, 16, 24, pcm), 1, 2, 48000, 16), "longer valid declared extension accepted");
        Check(!WasapiMixFormat.TryParse(extFloat.AsSpan(0, 17), out _), "short WAVEFORMATEX header refused");
        Check(!WasapiMixFormat.TryParse(extFloat.AsSpan(0, 39), out _), "truncated extensible GUID refused");
        Check(!WasapiMixFormat.TryParse(Format(0xfffe, 2, 48000, 32, 21), out _), "extension shorter than 22 refused");
        Check(!WasapiMixFormat.TryParse(Format(0xfffe, 2, 48000, 32, 24, ieee).AsSpan(0, 40), out _), "truncated declared extension refused");
        Check(!WasapiMixFormat.TryParse(Format(0xfffe, 2, 48000, 32, 22, new Guid("00000003-0000-0010-8000-00aa00389b72")), out _), "subtype GUID lookalike refused");
        Check(!WasapiMixFormat.TryParse(Format(0xfffe, 2, 48000, 32, 22, pcm, 33), out _), "valid bits cannot exceed container");
        Check(!WasapiMixFormat.TryParse(Format(0xfffe, 2, 48000, 32, 22, ieee, 24), out _), "float requires 32 valid bits");
        Check(!WasapiMixFormat.TryParse(Format(1, 2, 48000, 24), out _), "unsupported packed PCM24 refuses instead of writing fake silence");
        Check(!WasapiMixFormat.TryParse(Format(3, 2, 48000, 16), out _), "unsupported float16 refuses");
        Check(!WasapiMixFormat.TryParse(Format(1, 0, 48000, 16), out _), "zero channel format refuses");
        Check(!WasapiMixFormat.TryParse(Format(1, 2, 4000, 16), out _), "invalid WAV writer rate refuses");
        var badAlign = Format(1, 2, 48000, 16); badAlign[12] = 2;
        Check(!WasapiMixFormat.TryParse(badAlign, out _), "incorrect frame block alignment refuses");
        var badRate = Format(1, 2, 48000, 16); badRate[8] ^= 1;
        Check(!WasapiMixFormat.TryParse(badRate, out _), "inconsistent average byte rate refuses");
        Check(RecordingAudioWarning.Missing(false, false, false, false) is null, "no warning for intentional silent video");
        Check(RecordingAudioWarning.Missing(true, true, true, true) is null, "no warning when both requested tracks exist");
        Check(RecordingAudioWarning.Missing(true, false, false, false)?.Contains("System sound") == true, "missing system-only audio warned");
        Check(RecordingAudioWarning.Missing(false, true, false, false)?.Contains("Microphone") == true, "missing microphone-only audio warned");
        Check(RecordingAudioWarning.Missing(true, true, false, true)?.Contains("System sound") == true, "one missing requested track warned");
        Check(RecordingAudioWarning.Missing(true, true, false, false)?.Contains("System sound and microphone") == true, "both missing requested tracks warned");
        string video = Path.GetFullPath("video first.mp4"), audio = Path.GetFullPath("audio only.wav"), scratch = Path.GetFullPath("owned mux.mp4");
        var args = RecordingAudioMuxPlan.Arguments(video, audio, scratch);
        Check(args.SequenceEqual(new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-n", "-i", video, "-i", audio,
            "-map", "0:v:0", "-map", "1:a:0", "-map_metadata", "-1", "-map_chapters", "-1", "-c:v", "copy", "-c:a", "aac",
            "-ar", "48000", "-ac", "2", "-b:a", "128k", "-af", "apad", "-shortest", "-movflags", "+faststart", "-f", "mp4", scratch }),
            "mux explicitly maps captured audio and copies video with padded/trimmed audio");
        Check(RecordingAudioMuxPlan.Completed(0, "") && !RecordingAudioMuxPlan.Completed(1, "")
            && !RecordingAudioMuxPlan.Completed(0, "File already exists. Exiting."),
            "mux admission requires clean error-level stderr even on exit zero");
        bool samePath = false;
        try { RecordingAudioMuxPlan.Arguments(video, audio, video); } catch (ArgumentException) { samePath = true; }
        Check(samePath, "mux output must never alias original video");
        Check(RecordingAudioMuxPlan.Timeout(TimeSpan.Zero) == TimeSpan.FromSeconds(30)
            && RecordingAudioMuxPlan.Timeout(TimeSpan.FromSeconds(60)) == TimeSpan.FromSeconds(60)
            && RecordingAudioMuxPlan.Timeout(TimeSpan.FromHours(4)) == TimeSpan.FromSeconds(900), "mux timeout bounded and length aware");
        var closeGate = new RecordingAudioCloseGate(); int closed = 0;
        closeGate.RequestClose(() => closed++);
        Check(closed == 0, "stop timeout does not close resources under a pending worker");
        closeGate.WorkerCompleted(() => closed++);
        closeGate.RequestClose(() => closed++);
        closeGate.WorkerCompleted(() => closed++);
        Check(closed == 1, "late worker exit closes exactly once even after repeated stop/exit");
        closeGate = new RecordingAudioCloseGate(); closed = 0;
        closeGate.WorkerCompleted(() => closed++);
        Check(closed == 0, "early worker exit waits for stream stop before closing resources");
        closeGate.RequestClose(() => closed++);
        Check(closed == 1, "worker-first close occurs once");
        closeGate = new RecordingAudioCloseGate(); closed = 0;
        var gate = closeGate;
        using (var signal = new ManualResetEventSlim(false))
        {
            var late = Task.Run(() => { signal.Wait(); gate.WorkerCompleted(() => Interlocked.Increment(ref closed)); });
            gate.RequestClose(() => Interlocked.Increment(ref closed));
            Check(closed == 0, "delayed worker cannot close before its exit signal");
            signal.Set();
            Check(late.Wait(TimeSpan.FromSeconds(2)) && closed == 1, "delayed worker eventual close is bounded and once-only");
        }
    }
}
