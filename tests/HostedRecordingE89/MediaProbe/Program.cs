using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
using Windows.Media.Editing;
using Windows.Storage;
using Imaging = Windows.Graphics.Imaging;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                Test();
                return 0;
            }
            if (args.Length != 3 || !int.TryParse(args[1], out int width) || !int.TryParse(args[2], out int height) ||
                width is < 16 or > 2560 || height is < 16 or > 1440)
                return 2;
            using var file = File.OpenRead(args[0]);
            if (file.Length is < 16 or > (64L * 1024 * 1024)) return 2;
            string ext = Path.GetExtension(file.Name);
            var result = ext switch
            {
                ".gif" => DecodeGif(file, width, height),
                ".mp4" => DecodeMp4(file.Name, width, height).GetAwaiter().GetResult(),
                _ => throw new ArgumentException("Expected a synthetic GIF or MP4."),
            };
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Passed ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { error = ex.GetType().Name, hresult = $"0x{ex.HResult:X8}" }));
            return 1;
        }
    }

    private sealed record MediaResult(bool Codec, bool Dimensions, bool Silent, bool Red, bool Blue)
    {
        public bool Passed => Codec && Dimensions && Silent && Red && Blue;
    }

    private static (bool Red, bool Blue) Mark(byte blue, byte red) => (red - blue >= 30, blue - red >= 70);

    private static MediaResult DecodeGif(Stream stream, int width, int height)
    {
        var gif = new GifBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        bool red = false, blue = false, size = gif.Frames.Count > 1;
        byte[] one = new byte[4];
        foreach (var frame in gif.Frames)
        {
            size &= frame.PixelWidth == width && frame.PixelHeight == height;
            var bitmap = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            bitmap.CopyPixels(new Int32Rect(frame.PixelWidth / 2, frame.PixelHeight / 2, 1, 1), one, 4, 0);
            var mark = Mark(one[0], one[2]); red |= mark.Red; blue |= mark.Blue;
        }
        return new(true, size, true, red, blue);
    }

    private static async Task<MediaResult> DecodeMp4(string path, int width, int height)
    {
        var source = await StorageFile.GetFileFromPathAsync(path);
        var clip = await MediaClip.CreateFromFileAsync(source);
        var media = clip.GetVideoEncodingProperties();
        bool codec = media.Subtype.Equals("H264", StringComparison.OrdinalIgnoreCase) ||
            media.Subtype.Equals("AVC1", StringComparison.OrdinalIgnoreCase);
        var compose = new MediaComposition();
        compose.Clips.Add(clip);
        bool red = false, blue = false;
        for (int i = 0; i < 12 && !(red && blue); i++)
        {
            var when = TimeSpan.FromMilliseconds(110 + i * 149);
            if (when >= clip.OriginalDuration) break;
            using var thumbnail = await compose.GetThumbnailAsync(when, 32, 32, VideoFramePrecision.NearestFrame);
            var decoder = await Imaging.BitmapDecoder.CreateAsync(thumbnail);
            using var bmp = await decoder.GetSoftwareBitmapAsync(Imaging.BitmapPixelFormat.Bgra8, Imaging.BitmapAlphaMode.Ignore);
            byte[] pixels = new byte[checked(bmp.PixelWidth * bmp.PixelHeight * 4)];
            bmp.CopyToBuffer(pixels.AsBuffer());
            int center = (bmp.PixelHeight / 2 * bmp.PixelWidth + bmp.PixelWidth / 2) * 4;
            var mark = Mark(pixels[center], pixels[center+2]); red |= mark.Red; blue |= mark.Blue;
        }
        return new(codec, media.Width == width && media.Height == height, clip.EmbeddedAudioTracks.Count == 0, red, blue);
    }

    private static void Test()
    {
        using var gif = new MemoryStream();
        byte[] palette = new byte[768];
        palette[3] = 180; palette[8] = 255;
        using (var writer = new GifWriter(gif, 16, 16, palette))
        {
            writer.AddFrame(Enumerable.Repeat((byte)1, 256).ToArray(), 20);
            writer.AddFrame(Enumerable.Repeat((byte)2, 256).ToArray(), 20);
        }
        gif.Position = 0;
        if (!DecodeGif(gif, 16, 16).Passed) throw new InvalidOperationException("In-box GIF decode check failed.");
        Console.WriteLine("In-box WIC decoder verified on an in-memory two-color GIF; no screen capture.");
    }
}
