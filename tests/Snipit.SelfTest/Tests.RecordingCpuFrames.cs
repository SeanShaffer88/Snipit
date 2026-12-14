using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    public static void RecordingCpuFrames()
    {
        var layout = RecordingBgraLayout.Create(5, 3);
        Check(layout is { Width: 5, Height: 3, Stride: 20, ByteCount: 60 }, "recording CPU: odd-width BGRA frame stride is exact");
        layout.RequirePackedPlane(5, 3, 0, 20);
        Check(Throws<InvalidDataException>(() => layout.RequirePackedPlane(5, 3, 0, 24))
            && Throws<InvalidDataException>(() => layout.RequirePackedPlane(5, 3, 4, 20))
            && Throws<InvalidDataException>(() => layout.RequirePackedPlane(4, 3, 0, 20))
            && Throws<InvalidDataException>(() => layout.RequirePackedPlane(5, 3, 0, -20)),
            "recording CPU: padded, offset, reversed and wrong-size planes fail closed");
        Check(Throws<InvalidDataException>(() => RecordingBgraLayout.Create(int.MaxValue, int.MaxValue))
            && Throws<InvalidDataException>(() => RecordingBgraLayout.Create(0, 10))
            && Throws<InvalidDataException>(() => RecordingBgraLayout.Create(8192, 8192)),
            "recording CPU: invalid/oversized allocations are rejected before multiplication or allocation");
        Check(Throws<InvalidDataException>(() => layout.ResolveCrop(new RectPx(-1, 0, 2, 2)))
            && Throws<InvalidDataException>(() => layout.ResolveCrop(new RectPx(int.MaxValue, 0, 3, 2)))
            && Throws<InvalidDataException>(() => layout.ResolveCrop(new RectPx(4, 1, 2, 2))),
            "recording CPU: invalid or crossing crop is rejected, not clipped or shifted");

        var crop = layout.ResolveCrop(new RectPx(3, 1, 2, 2));
        var original = Enumerable.Range(0, layout.ByteCount).Select(i => (byte)i).ToArray();
        var bits = new byte[16];
        PixelBlit.Copy(original, layout.Stride, crop.X, crop.Y, bits, 8, 0, 0, crop.Width, crop.Height);
        Check(bits.SequenceEqual(original[32..40].Concat(original[52..60])) && original[59] == 59,
            "recording CPU: right/bottom crop selects exactly its pixels without changing the source");

        using var slots = new RecordingFrameBuffers(16);
        var owned = Enumerable.Range(0, slots.Capacity).Select(_ => slots.TryRent()!).ToArray();
        owned[0].Pixels[0] = 91;
        Check(slots.TryRent() is null && owned.Select(lease => lease.Pixels).Distinct().Count() == slots.Capacity,
            "recording CPU: slow encoder cannot produce an unbounded pool or overwrite a held frame");
        var undeliveredBuffer = owned[1].Pixels;
        owned[1].Dispose(); // e.g. replacing an undelivered queue item
        using var replacement = slots.TryRent()!;
        Check(ReferenceEquals(undeliveredBuffer, replacement.Pixels) && owned[0].Pixels[0] == 91
            && Throws<ObjectDisposedException>(() => { _ = owned[1].Pixels; }),
            "recording CPU: only the released slot is eligible for reuse");
        owned[1].Dispose();
        Check(slots.TryRent() is null, "recording CPU: a stale double return cannot release the replacement's lease");
        slots.Dispose(); // equivalent to stopping with frames still owned by media pipeline
        Check(slots.TryRent() is null && owned[0].Pixels[0] == 91,
            "recording CPU: closed pool denies new rentals but leaves in-flight contents intact");
        foreach (var lease in owned) lease.Dispose();
        Check(slots.TryRent() is null && Throws<ObjectDisposedException>(() => { _ = owned[0].Pixels; }),
            "recording CPU: late completion after disposal cannot revive the pool");
        Check(new RecordingFrameBuffers(48 * 1024 * 1024).Capacity == 3
            && Throws<InvalidDataException>(() => new RecordingFrameBuffers(60 * 1024 * 1024)),
            "recording CPU: sample memory budget applies to capacity, not a growing queue");

        var testRoot = Directory.CreateTempSubdirectory("snipit-cpu-stop-");
        var final = Path.Combine(testRoot.FullName, "capture.gif");
        try
        {
            string stage;
            using (var output = new RecordingOutput(final, gif: true))
            {
                stage = output.ScratchPath;
                output.Stream.WriteByte(71); // a partial header is not a frame
                Check(Throws<OperationCanceledException>(() => RecordingOutput.FinishEncodingAsync(
                        Task.FromCanceled(new CancellationToken(true)), TimeSpan.Zero).GetAwaiter().GetResult())
                    && Throws<InvalidDataException>(() => output.Publish(0)),
                    "recording CPU: cancelled copy and partial header cannot report a completed recording");
            }
            Check(!File.Exists(final) && !File.Exists(stage), "recording CPU: cancelled/failed frame leaves no final or owned partial");
        }
        finally { testRoot.Delete(); }
    }
}
