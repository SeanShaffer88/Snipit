using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    public static void RecordingCpuDuration()
    {
        static TimeSpan Ms(int n) => TimeSpan.FromMilliseconds(n);
        var nominal = Ms(100);
        var requested = Ms(3000);
        int[] arrivals = { 0, 110, 220, 340, 480, 690, 820, 990, 1160,
            1390, 1510, 1780, 1900, 2150, 2320, 2570, 2800 };

        // Replay the native contention: no Processed callbacks until well
        // beyond the old four-frame limit. Each marker starts as actual input.
        using var slots = new RecordingFrameBuffers(640 * 360 * 4);
        var pending = new Queue<RecordingFrameBuffers.Lease>();
        var actualMarkers = new List<byte>();
        int peak = 0;
        bool allRecorded = true;
        for (int i = 0; i < arrivals.Length; i++)
        {
            byte marker = (byte)((arrivals[i] / 200) % 2 == 0 ? 11 : 22);
            var rented = slots.TryRent();
            if (rented is null) { allRecorded = false; break; }
            rented.Pixels[0] = marker;
            pending.Enqueue(rented);
            actualMarkers.Add(marker);
            peak = Math.Max(peak, pending.Count);
            // Simulated native completion releases a slot only after lookahead.
            if (i >= 11) pending.Dequeue().Dispose();
            if (i is > 0 and < 11)
                allRecorded &= pending.Peek().Pixels[0] == 11;
        }
        Check(allRecorded && peak >= 12 && slots.Capacity == 32,
            "recording CPU replay: late Processed keeps borrowed pixels intact without four-slot starvation");
        Check(actualMarkers.Count == arrivals.Length &&
              actualMarkers.Zip(actualMarkers.Skip(1), (a, b) => a != b).Count(changed => changed) > 4 &&
              pending.Last().Pixels[0] == actualMarkers.Last(),
            "recording CPU replay: preserves changing scene through the last captured sample");
        while (pending.Count > 0) pending.Dequeue().Dispose();

        // The isolated guest saw 31 eligible source events in six seconds.
        // Reproduce irregular low-rate arrivals with no releases before stop.
        var sixSecondInput = Enumerable.Range(0, 31).Select(i => i * 195 + i % 3 * 9).ToArray();
        var sixOwned = new List<RecordingFrameBuffers.Lease>();
        foreach (var time in sixSecondInput)
        {
            var sample = slots.TryRent();
            if (sample is null) break;
            sample.Pixels[0] = (byte)((time / 200) % 2);
            sixOwned.Add(sample);
        }
        try
        {
            var markers = sixOwned.Select(sample => sample.Pixels[0]).ToArray();
            TimeSpan sixEnd = CpuRecordingTiming.MediaEnd(new PauseClock(), Ms(750), Ms(6750));
            var sixTail = CpuRecordingTiming.FinalFrameDuration(Ms(sixSecondInput[^1]), sixEnd, nominal);
            Check(markers.Length == 31 && markers.Take(14).Distinct().Count() == 2
                && markers.Skip(16).Distinct().Count() == 2 && sixEnd == Ms(6000)
                && Ms(sixSecondInput[^1]) + sixTail == sixEnd,
                "recording CPU replay: six seconds of intermittent moving input remain covered with releases delayed through stop");
        }
        finally { foreach (var sample in sixOwned) sample.Dispose(); }

        using var large = new RecordingFrameBuffers(3840 * 2160 * 4);
        Check((long)large.Capacity * 3840 * 2160 * 4 <= RecordingFrameBuffers.MaxBufferedBytes
            && large.Capacity == 5, "recording CPU replay: large crops retain the same total byte ceiling");

        var clock = new PauseClock();
        var captureStart = Ms(550);
        var end = CpuRecordingTiming.MediaEnd(clock, captureStart, captureStart + requested);
        var tail = CpuRecordingTiming.FinalFrameDuration(Ms(arrivals[^1]), end, nominal);
        Check(end == requested && tail == Ms(200) && Ms(arrivals[^1]) + tail == end,
            "recording CPU replay: variable arrivals and final real frame cover the measured 3-second interval");
        Check(!Throws<InvalidDataException>(() => CpuRecordingTiming.RequireRequestedTime(requested, end, nominal)),
            "recording CPU replay: an actual full requested interval qualifies");
        var lateStart = CpuRecordingTiming.MediaEnd(clock, Ms(1000), Ms(3000));
        Check(lateStart == Ms(2000) &&
            Throws<InvalidDataException>(() => CpuRecordingTiming.RequireRequestedTime(requested, lateStart, nominal)),
            "recording CPU replay: late first picture cannot fabricate the missing start of a fixed-duration clip");
        clock.Pause(Ms(1800));
        clock.Resume(Ms(2800));
        Check(CpuRecordingTiming.MediaEnd(clock, captureStart, captureStart + Ms(4000)) == requested,
            "recording CPU replay: explicit pause does not lengthen the final frame");
        Check(!CpuRecordingTiming.MaterialCaptureLoss(TimeSpan.Zero, nominal)
            && !CpuRecordingTiming.MaterialCaptureLoss(Ms(400), nominal)
            && CpuRecordingTiming.MaterialCaptureLoss(Ms(401), nominal),
            "recording CPU replay: a still or intermittent source is distinct from observed encoder loss");
        Check(!Throws<InvalidDataException>(() => CpuRecordingTiming.RequirePlaybackTime(end, Ms(2930), nominal))
            && Throws<InvalidDataException>(() => CpuRecordingTiming.RequirePlaybackTime(end, Ms(600), nominal))
            && Throws<InvalidDataException>(() => CpuRecordingTiming.RequirePlaybackTime(end, TimeSpan.Zero, nominal)),
            "recording CPU replay: reported video duration must agree with measured time");

        var fixture = Directory.CreateTempSubdirectory("snipit-duration-proof-");
        try
        {
            string output = Path.Combine(fixture.FullName, "test.mp4");
            string scratch;
            using (var staged = new RecordingOutput(output, gif: false))
            {
                scratch = staged.ScratchPath;
                staged.Stream.WriteByte(91); // even nonempty output can be materially short
                Check(Throws<InvalidDataException>(() => {
                    CpuRecordingTiming.RequireCoverage(Ms(2400), nominal);
                    staged.Publish(4);
                }),
                "recording CPU replay: the 4-frame, 13-drop pressure pattern cannot publish a held last frame");
            }
            Check(!File.Exists(output) && !File.Exists(scratch), "recording CPU replay: rejected clip leaves no final or private partial");
        }
        finally { fixture.Delete(); }
    }
}
