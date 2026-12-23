using System.Globalization;
using Snipit.Core;
using Windows.Storage;

namespace Snipit;

internal static class RecordingClipExport
{
    /// <summary>Trims into an owned staging file and publishes without replacing any path.</summary>
    public static async Task SaveAsync(string ffmpeg, string input, string output, TimeSpan start, TimeSpan end,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Path.GetExtension(input).Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
            !Path.GetExtension(output).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose an MP4 output file.");
        input = Path.GetFullPath(input);
        var from = await StorageFile.GetFileFromPathAsync(input).AsTask(cancellationToken).ConfigureAwait(false);
        var source = await from.Properties.GetVideoPropertiesAsync().AsTask(cancellationToken).ConfigureAwait(false);
        TimeSpan duration = source.Duration;
        // The playback and metadata providers can round the last frame differently.
        if (end > duration && end - duration <= TimeSpan.FromMilliseconds(50)) end = duration;
        if (start < TimeSpan.Zero || end > duration || end - start < TimeSpan.FromMilliseconds(100))
            throw new ArgumentOutOfRangeException(nameof(end), "Choose at least 0.1 seconds inside the recording.");

        using var stage = new RecordingOutput(output, gif: false);
        stage.Stream.Dispose();
        static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.000000", CultureInfo.InvariantCulture);
        // Seek on the output side and re-encode. Stream copy and the Windows
        // transcoder can retain frames from before the requested start.
        string[] args =
        [
            "-nostdin", "-hide_banner", "-loglevel", "error", "-y",
            "-i", input, "-ss", Seconds(start), "-t", Seconds(end - start),
            "-map", "0:v:0", "-map", "0:a:0?", "-map_metadata", "-1", "-map_chapters", "-1",
            "-c:v", "h264_mf", "-pix_fmt", "nv12", "-c:a", "aac", "-b:a", "128k",
            "-movflags", "+faststart", stage.ScratchPath
        ];
        var (exit, tail) = await FfmpegExport.RunAsync(ffmpeg, args, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            Log.Warn($"Recording trim encoder failed ({exit}): {tail}");
            throw new InvalidOperationException("FFmpeg could not encode the clip. See the log for details.");
        }
        var to = await StorageFile.GetFileFromPathAsync(stage.ScratchPath).AsTask(cancellationToken).ConfigureAwait(false);
        var result = await to.Properties.GetVideoPropertiesAsync().AsTask(cancellationToken).ConfigureAwait(false);
        double expectedMs = (end - start).TotalMilliseconds;
        if (result.Duration <= TimeSpan.Zero || result.Width == 0 || result.Height == 0 ||
            Math.Abs(result.Duration.TotalMilliseconds - expectedMs) > 150)
            throw new InvalidDataException("The exported video did not match the selected clip length.");
        cancellationToken.ThrowIfCancellationRequested();
        stage.Publish(1);
    }
}
