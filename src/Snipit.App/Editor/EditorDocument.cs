using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

/// <summary>A local, versioned project: a lossless base image plus the current annotation objects.</summary>
internal static class EditorDocument
{
    public const string Extension = ".snipit";
    private const int Version = 1;
    private const int MaxPixels = 100_000_000;
    private const int MaxPngBytes = 420_000_000;
    private const int MaxMetadataBytes = 16_000_000;
    private const int MaxShapes = 20_000;
    private const int MaxSteps = 1_000_000;

    internal sealed record Contents(BitmapSource Image, IReadOnlyList<EditShape> Shapes, int NextStep);
    private sealed record Metadata(int Version, EditShape[] Shapes, int NextStep);

    public static BitmapSource CreateWhiteboard(int width = 1280, int height = 720)
    {
        if (width is < 16 or > 4096 || height is < 16 or > 4096)
            throw new ArgumentException("Whiteboard width and height must be 16 to 4096 pixels.");
        int stride = width * 4;
        byte[] white = new byte[stride * height];
        Array.Fill(white, byte.MaxValue);
        var board = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, white, stride);
        board.Freeze();
        return board;
    }

    public static void Save(string path, BitmapSource image, IReadOnlyList<EditShape> shapes, int nextStep, bool overwrite = true)
    {
        CheckDimensions(image.PixelWidth, image.PixelHeight);
        var metadata = new Metadata(Version, shapes.ToArray(), nextStep);
        Validate(metadata, image.PixelWidth, image.PixelHeight);
        byte[] description = JsonSerializer.SerializeToUtf8Bytes(metadata);
        if (description.Length > MaxMetadataBytes) throw new InvalidDataException("This project has too many annotation details to save.");

        string temporary = Path.GetFullPath(path) + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                created = true;
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    using (var png = zip.CreateEntry("image.png", CompressionLevel.NoCompression).Open())
                    {
                        // WPF needs a seekable encoder destination; a ZIP entry is write-only.
                        // Use an automatically removed file to avoid a second large image in memory.
                        using var encoded = new FileStream(temporary + ".png", FileMode.CreateNew, FileAccess.ReadWrite,
                            FileShare.None, 64 * 1024, FileOptions.DeleteOnClose);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(image));
                        encoder.Save(encoded);
                        if (encoded.Length > MaxPngBytes) throw new InvalidDataException("The project image is too large to save.");
                        encoded.Position = 0;
                        encoded.CopyTo(png);
                    }
                    using var annotations = zip.CreateEntry("annotations.json", CompressionLevel.Fastest).Open();
                    annotations.Write(description);
                }
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite);
        }
        finally { if (created) File.Delete(temporary); }
    }

    public static bool SaveTracked(string path, BitmapSource image, IReadOnlyList<EditShape> shapes, int nextStep,
        CaptureLibrary? catalog = null)
    {
        Save(path, image, shapes, nextStep);
        return CaptureLibrary.TrackSaved(path, LibraryKind.Project, catalog);
    }

    public static Contents Open(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count != 2 || zip.GetEntry("image.png") is not { } imageEntry
            || zip.GetEntry("annotations.json") is not { } annotationEntry)
            throw new InvalidDataException("This file is not a Snipit project.");

        var annotations = JsonSerializer.Deserialize<Metadata>(ReadEntry(annotationEntry, MaxMetadataBytes))
            ?? throw new InvalidDataException("This project has no annotation information.");
        if (annotations.Version != Version)
            throw new InvalidDataException("This project version is not supported.");

        byte[] png = ReadEntry(imageEntry, MaxPngBytes);
        if (png.Length < 24 || BinaryPrimitives.ReadUInt64BigEndian(png) != 0x89504E470D0A1A0A
            || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException("The project image is not a PNG.");
        int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
        CheckDimensions(width, height);
        Validate(annotations, width, height);
        using var data = new MemoryStream(png, writable: false);
        var decoded = new PngBitmapDecoder(data, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var bitmap = decoded.Frames[0];
        if (bitmap.PixelWidth != width || bitmap.PixelHeight != height)
            throw new InvalidDataException("The project image dimensions do not match.");
        bitmap.Freeze();
        return new Contents(bitmap, annotations.Shapes, annotations.NextStep);
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length <= 0 || entry.Length > limit)
            throw new InvalidDataException("The project is empty or too large.");
        byte[] bytes = new byte[(int)entry.Length];
        using var stream = entry.Open();
        stream.ReadExactly(bytes);
        if (stream.ReadByte() >= 0) throw new InvalidDataException("The project data size does not match.");
        return bytes;
    }

    private static void CheckDimensions(int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
            throw new InvalidDataException("A project image can have at most 100 million pixels.");
    }

    internal static void ValidateResizeAnnotations(EditShape[] shapes, int nextStep, int width, int height) =>
        Validate(new Metadata(Version, shapes, nextStep), width, height);

    private static void Validate(Metadata data, int width, int height)
    {
        if (data.Shapes is null || data.Shapes.Length > MaxShapes || data.NextStep is < 1 or > MaxSteps)
            throw new InvalidDataException("The project annotation list is not valid.");
        double range = CoordinateLimit(width, height);
        bool Coordinate(double value) => double.IsFinite(value) && Math.Abs(value) <= range;
        foreach (EditShape? shape in data.Shapes)
        {
            if (shape is null || !Enum.IsDefined(shape.Kind) || shape.Width is < 0.1 or > 1024 || !double.IsFinite(shape.Width)
                || !Coordinate(shape.X1) || !Coordinate(shape.Y1) || !Coordinate(shape.X2) || !Coordinate(shape.Y2)
                || shape.Color is null || shape.Color.Length is not (7 or 9) || shape.Color[0] != '#'
                || !shape.Color.AsSpan(1).ContainsOnlyHex()
                || shape.Text?.Length > 100_000 || shape.Number is < 0 or >= MaxSteps
                || shape.Points is { } pts && (pts.Length > 200_000 || pts.Length % 2 != 0 || pts.Any(p => !Coordinate(p))))
                throw new InvalidDataException("One or more project annotations are not valid.");
        }
    }

    internal static double CoordinateLimit(int width, int height) => Math.Max(width, height) * 4d + 1024;

    private static bool ContainsOnlyHex(this ReadOnlySpan<char> text)
    {
        foreach (char c in text)
            if (!char.IsAsciiHexDigit(c)) return false;
        return true;
    }
}
