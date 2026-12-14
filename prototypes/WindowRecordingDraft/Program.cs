using System.Buffers.Binary;
using Snipit.WindowRecordingDraft;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var dir = Directory.CreateTempSubdirectory("snipit-window-draft-");
try
{
    var admission = new RecordingAdmission();
    WindowIdentity chosen = new(123, 345, 678);
    byte[] palette = new byte[768];
    var smallFrame = new byte[16 * 16];
    string PathFor(string name) => Path.Combine(dir.FullName, name + ".gif");
    WindowGifDraft Start(string name, int width = 16, int height = 16) =>
        admission.TryStartWindow(chosen, chosen, width, height, PathFor(name), palette).Clip
        ?? throw new InvalidOperationException("Could not start the isolated draft.");
    static TimeSpan At(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);
    void CleanScratch() => Check(dir.GetFiles("*.partial").Length == 0, "No owned partial GIF may remain after stop.");

    Check(admission.TryStartWindow(null, chosen, 16, 16, PathFor("no-target"), palette).Rejection == Rejection.NoWindow,
        "There must be an explicit selection.");
    Check(admission.TryStartWindow(chosen, chosen with { ThreadId = 999 }, 16, 16, PathFor("changed"), palette).Rejection == Rejection.StaleWindow,
        "A reused or stale selection must not start.");
    Check(admission.TryStartWindow(chosen, chosen, 961, 16, PathFor("huge"), palette).Rejection == Rejection.UnsupportedSize,
        "Wrong source dimensions are not an instruction to crop a monitor.");
    foreach (var lane in Enum.GetValues<ExistingLane>())
    {
        var lease = admission.TryReserveExisting(lane) ?? throw new InvalidOperationException("Existing lane could not reserve.");
        Check(admission.TryStartWindow(chosen, chosen, 16, 16, PathFor("busy"), palette).Rejection == Rejection.Busy,
            "Every existing lane must exclude a new window start.");
        lease.Dispose();
        using var next = admission.TryReserveExisting(lane);
        lease.Dispose();
        Check(next is not null && admission.TryReserveExisting(ExistingLane.MonitorOrRegion) is null,
            "A stale disposal may not release another owner.");
    }
    Check(dir.GetFiles().Length == 0, "Inputs and reservation must not create a file.");

    using (var clip = Start("cancel"))
    {
        Check(clip.Target == chosen && admission.TryReserveExisting(ExistingLane.Scheduled) is null,
            "A window clip holds one lease with an immutable target.");
        Check(clip.Append(clip.SourceToken, 16, 16, smallFrame, At(0)) == Offer.Accepted, "First window frame was not accepted.");
        Check(clip.Append(clip.SourceToken, 16, 16, smallFrame, At(125)) == Offer.Accepted, "Second window frame was not accepted.");
        Check(!File.Exists(PathFor("cancel")), "No final file before terminal state.");
        Check(clip.Stop(End.Cancelled, At(200)) is { Saved: false, Frames: 0, Reason: End.Cancelled }, "Cancel must not save.");
        CleanScratch();
    }
    using (var clip = Start("early"))
        Check(clip.Stop(End.TargetClosed, At(20)) is { Saved: false, Reason: End.TargetClosed }, "Close before frames must not save.");

    using (var clip = Start("foreign"))
    {
        clip.Append(clip.SourceToken, 16, 16, smallFrame, At(0));
        Check(clip.Append(new object(), 16, 16, smallFrame, At(125)) == Offer.Finished &&
            clip.Result is { Saved: false, Reason: End.WrongSource }, "A frame from another source fails closed.");
        CleanScratch();
    }
    using (var clip = Start("resize"))
    {
        clip.Append(clip.SourceToken, 16, 16, smallFrame, At(0));
        Check(clip.Append(clip.SourceToken, 32, 16, new byte[512], At(125)) == Offer.Finished &&
            clip.Result is { Saved: false, Reason: End.InvalidFrame }, "A resized frame must not enter the clip.");
        CleanScratch();
    }

    using (var clip = Start("stop-race"))
    {
        clip.Append(clip.SourceToken, 16, 16, smallFrame, At(0));
        Check(clip.Append(clip.SourceToken, 16, 16, smallFrame, At(124)) == Offer.Ignored, "The sink cannot exceed 8 FPS.");
        clip.Append(clip.SourceToken, 16, 16, smallFrame, At(500));
        var stop = Task.Run(() => clip.Stop(End.ManualStop, At(750)));
        var closed = Task.Run(() => clip.Stop(End.TargetClosed, At(750)));
        await Task.WhenAll(stop, closed);
        Check(stop.Result == closed.Result && stop.Result is { Saved: true, Frames: 2 }, "Racing terminal events must share a single save outcome.");
        byte[] bytes = File.ReadAllBytes(PathFor("stop-race"));
        Check(bytes.AsSpan(0, 6).SequenceEqual("GIF89a"u8) && bytes[^1] == 0x3B &&
            bytes.AsSpan(800, 2).SequenceEqual(new byte[] { 0x21, 0xF9 }) &&
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(804, 2)) == 50,
            "A final GIF needs a trailer and the previous frame's actual hold time.");
        Check(clip.Append(clip.SourceToken, 16, 16, smallFrame, At(1000)) == Offer.Finished, "A post-stop frame must not be consumed.");
        CleanScratch();
    }

    using (var clip = Start("collision"))
    {
        clip.Append(clip.SourceToken, 16, 16, smallFrame, At(0));
        File.WriteAllText(PathFor("collision"), "existing user file");
        Check(clip.Stop(End.ManualStop, At(150)) is { Saved: false, Reason: End.OutputFailure }
            && File.ReadAllText(PathFor("collision")) == "existing user file", "A late file collision must preserve the user's file.");
        CleanScratch();
    }

    using (var clip = Start("clock"))
    {
        clip.Append(clip.SourceToken, 16, 16, smallFrame, At(0));
        Check(clip.Append(clip.SourceToken, 16, 16, smallFrame, At(10000)) == Offer.Finished &&
            clip.Result is { Saved: true, Reason: End.TimeLimit, Frames: 1 }, "The duration cap must reject the next frame and finish the earlier one.");
        CleanScratch();
    }

    using (var clip = Start("size", 960, 540))
    {
        byte[] noisy = new byte[960 * 540];
        new Random(777).NextBytes(noisy);
        for (int i = 0; i < WindowGifDraft.MaxFrames; ++i)
            if (clip.Append(clip.SourceToken, 960, 540, noisy, At(i * 125)) == Offer.Finished) break;
        Check(clip.Result is { Saved: true, Reason: End.SizeLimit }
            && new FileInfo(PathFor("size")).Length < WindowGifDraft.MaxBytes, "Noisy input must finish a bounded GIF before the byte cap.");
        CleanScratch();
    }
    Console.WriteLine("Window recording draft: explicit lease, no fallback, stale target, cancellation, closure, race, timestamps, collision, and caps passed.");
}
finally { dir.Delete(recursive: true); }
