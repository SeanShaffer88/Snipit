using Snipit.Core;

namespace Snipit.SelfTest;

internal static partial class Tests
{
    public static void RecordingArtifacts()
    {
        var root = Directory.CreateTempSubdirectory("snipit-recording-test-");
        try
        {
            string final = Path.Combine(root.FullName, "capture.mp4");
            string foreign = final + ".tmp";
            File.WriteAllText(foreign, "not ours");
            string scratch;
            using (var empty = new RecordingOutput(final, gif: false))
            {
                scratch = empty.ScratchPath;
                Check(!File.Exists(final) && File.Exists(scratch), "recording: start creates only unique scratch");
                Check(Throws<InvalidDataException>(() => empty.Publish(0)), "recording: zero frames are not saved");
                Check(Throws<InvalidDataException>(() => empty.Publish(1)), "recording: encoder success with an empty file is rejected");
            }
            Check(!File.Exists(scratch) && !File.Exists(final) && File.ReadAllText(foreign) == "not ours",
                "recording: cleanup removes only our scratch");

            if (OperatingSystem.IsWindows())
            {
                string moved = Path.Combine(root.FullName, "renamed-pending.mp4");
                using (var pendingOutput = new RecordingOutput(final, gif: false, allowPendingDelete: true))
                {
                    scratch = pendingOutput.ScratchPath;
                    File.Move(scratch, moved);
                    File.WriteAllText(scratch, "replacement");
                    pendingOutput.DiscardPending();
                }
                Check(!File.Exists(moved) && File.ReadAllText(scratch) == "replacement",
                    "recording: session-end cleanup follows the owned handle and preserves replacement bytes");
            }

            File.WriteAllText(final, "before");
            Check(Throws<IOException>(() => { using var prior = new RecordingOutput(final, gif: false); }),
                "recording: an existing destination cannot be opened for replacement");
            Check(File.ReadAllText(final) == "before", "recording: existing destination is unchanged");
            File.Delete(final);

            using (var raced = new RecordingOutput(final, gif: false))
            {
                scratch = raced.ScratchPath;
                raced.Stream.WriteByte(42);
                File.WriteAllText(final, "later");
                Check(Throws<IOException>(() => raced.Publish(1)), "recording: late destination creation is refused");
            }
            Check(!File.Exists(scratch) && File.ReadAllText(final) == "later",
                "recording: late destination is unchanged and own scratch is removed");
            File.Delete(final);

            using (var completed = new RecordingOutput(final, gif: false))
            {
                completed.Stream.WriteByte(31);
                Check(!File.Exists(final), "recording: data is not exposed until publication");
                completed.Publish(1);
                Check(!File.Exists(completed.ScratchPath) && File.ReadAllBytes(final).SequenceEqual(new byte[] { 31 }),
                    "recording: a finished nonempty scratch is moved to the final filename");
            }
            using (var gif = new RecordingOutput(Path.Combine(root.FullName, "capture.gif"), gif: true))
            {
                gif.Stream.WriteByte(32);
                Check(Throws<InvalidDataException>(() => gif.Publish(0)) && !File.Exists(gif.FinalPath),
                    "recording: GIF header data without a frame is not published");
            }

            var pending = new TaskCompletionSource<bool>();
            Check(Throws<TimeoutException>(() => RecordingOutput.FinishEncodingAsync(pending.Task, TimeSpan.Zero).GetAwaiter().GetResult()),
                "recording: an incomplete encoder reports a timeout");
            Check(Throws<OperationCanceledException>(() => RecordingOutput.FinishEncodingAsync(
                    Task.FromCanceled(new CancellationToken(true)), TimeSpan.FromSeconds(1)).GetAwaiter().GetResult()),
                "recording: a cancelled encoder does not report success");
            Check(Throws<InvalidOperationException>(() => RecordingOutput.FinishEncodingAsync(
                    Task.FromException(new InvalidOperationException("fixture fault")), TimeSpan.FromSeconds(1)).GetAwaiter().GetResult()),
                "recording: encoder fault reaches the caller");
            RecordingOutput.FinishEncodingAsync(Task.CompletedTask, TimeSpan.Zero).GetAwaiter().GetResult();
        }
        finally
        {
            foreach (var file in root.EnumerateFiles()) file.Delete();
            root.Delete();
        }
    }

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
    }
}
