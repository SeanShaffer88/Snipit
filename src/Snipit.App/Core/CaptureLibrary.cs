using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snipit;

// These values are stored in the capture library. Append new kinds.
internal enum LibraryKind { Image, Recording, Pdf, Frames, Project }

internal sealed record LibraryEntry(string Path, DateTimeOffset SavedAt, LibraryKind Kind, string[] Tags)
{
    public string DisplayName => System.IO.Path.GetFileName(Path);
}

/// <summary>Keeps recent capture paths and user-entered tags locally. The index never stores image text.</summary>
internal sealed class CaptureLibrary(string catalogPath, string? portableRoot = null)
{
    private const int MaxEntries = 2000;
    private const int MaxIndexBytes = 8_000_000;
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> LegacyExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".mp4", ".pdf", ".apng", ".tga" };

    private sealed record StoredEntry(string Path, DateTimeOffset SavedAt, LibraryKind Kind, string[] Tags,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PortablePath);

    public static CaptureLibrary Local() => new(Path.Combine(AppPaths.DataDir, "capture-library.json"),
        AppPaths.Portable ? AppPaths.DataDir : null);

    public static bool TrackSaved(string path, LibraryKind kind, CaptureLibrary? catalog = null)
    {
        try
        {
            if (kind == LibraryKind.Frames ? !Directory.Exists(path) : !File.Exists(path))
                return false;
            (catalog ?? Local()).Remember(new LibraryEntry(Path.GetFullPath(path), DateTimeOffset.UtcNow, kind, []));
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn("Capture saved, but it could not be added to the Library: " + ex.Message);
            return false;
        }
    }

    public void Remember(LibraryEntry entry) => Update(entries =>
    {
        var current = entries.FirstOrDefault(e => Paths.Equals(e.Path, entry.Path));
        return entry with { Tags = current?.Tags ?? entry.Tags };
    });

    public void SetTags(LibraryEntry entry, string input)
    {
        string[] tags = input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tags.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 12 || tags.Any(t => t.Length > 40 || t.Any(char.IsControl)))
            throw new ArgumentException("Use up to 12 tags, with a maximum of 40 characters per tag.");
        Update(_ => entry with { Tags = NormalizeTags(tags) });
    }

    public static string[] NormalizeTags(IEnumerable<string> tags) =>
        tags.Select(t => t.Trim()).Where(t => t.Length > 0 && t.Length <= 40 && !t.Any(char.IsControl))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();

    public IReadOnlyList<LibraryEntry> List(string outputFolder)
    {
        var result = new Dictionary<string, LibraryEntry>(Paths);
        foreach (var entry in Read())
        {
            bool found = entry.Kind == LibraryKind.Frames ? Directory.Exists(entry.Path) : File.Exists(entry.Path);
            if (found) result[entry.Path] = entry;
        }
        // Older captures predate the index. Look at the configured output folder only, never recurse.
        var legacy = new PriorityQueue<LibraryEntry, DateTimeOffset>();
        if (Directory.Exists(outputFolder))
            foreach (var file in new DirectoryInfo(outputFolder).EnumerateFiles())
            {
                if (LegacyKind(file.Name) is not { } kind || result.ContainsKey(file.FullName)) continue;
                var entry = new LibraryEntry(file.FullName, file.LastWriteTimeUtc, kind, []);
                legacy.Enqueue(entry, entry.SavedAt);
                if (legacy.Count > MaxEntries) legacy.Dequeue();
            }
        foreach (var pair in legacy.UnorderedItems) result[pair.Element.Path] = pair.Element;
        return result.Values.OrderByDescending(e => e.SavedAt).ThenBy(e => e.Path, Paths).Take(MaxEntries).ToArray();
    }

    public static LibraryKind? LegacyKind(string name)
    {
        string ext = Path.GetExtension(name), stem = Path.GetFileNameWithoutExtension(name);
        if (!LegacyExtensions.Contains(ext)) return null;
        bool recording = name.StartsWith("recording-", StringComparison.OrdinalIgnoreCase);
        bool stamped = stem.Length >= 15 && stem[..8].All(char.IsAsciiDigit) && stem[8] == '-'
            && stem[9..15].All(char.IsAsciiDigit);
        if (!recording && !stamped) return null;
        if (recording || ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase)) return LibraryKind.Recording;
        return ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? LibraryKind.Pdf : LibraryKind.Image;
    }

    public static bool Matches(LibraryEntry entry, string query) =>
        entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
        || entry.Tags.Any(tag => tag.Contains(query, StringComparison.OrdinalIgnoreCase));

    private LibraryEntry[] Read()
    {
        if (!File.Exists(catalogPath)) return [];
        using var file = new FileStream(catalogPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > MaxIndexBytes) throw new InvalidDataException("This capture library is too large to read.");
        var items = JsonSerializer.Deserialize<StoredEntry[]>(file) ?? [];
        if (items.Length > MaxEntries || items.Any(e => e is null || string.IsNullOrWhiteSpace(e.Path)
            || !Path.IsPathFullyQualified(e.Path) || e.Tags is null || e.Tags.Length > 12
            || e.Tags.Any(t => t is null || t.Length > 40 || t.Any(char.IsControl)) || !Enum.IsDefined(e.Kind)
            || (e.PortablePath is not null && !IsSafeRelativePath(e.PortablePath))))
            throw new InvalidDataException("The capture library is not valid. It has not changed.");
        return items.Select(e => new LibraryEntry(
            portableRoot is not null && e.PortablePath is not null
                ? Path.GetFullPath(e.PortablePath, Path.GetFullPath(portableRoot))
                : e.Path,
            e.SavedAt, e.Kind, e.Tags)).ToArray();
    }

    private static bool IsSafeRelativePath(string value)
    {
        if (string.IsNullOrEmpty(value) || Path.IsPathRooted(value)) return false;
        return value.Split('/', '\\').All(part =>
            part.Length > 0 && part is not "." and not ".." && !part.EndsWith('.') && !part.EndsWith(' ')
            && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private StoredEntry ToStored(LibraryEntry entry)
    {
        // Only paths below this portable Data folder follow the app.
        // Keep an absolute path for older readers and for external captures.
        string? relative = null;
        if (portableRoot is not null)
        {
            var candidate = Path.GetRelativePath(portableRoot, entry.Path);
            if (IsSafeRelativePath(candidate)) relative = candidate;
        }
        return new StoredEntry(entry.Path, entry.SavedAt, entry.Kind, entry.Tags, relative);
    }

    private void Update(Func<LibraryEntry[], LibraryEntry> change)
    {
        string identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(catalogPath).ToUpperInvariant())));
        using var mutex = new Mutex(false, $@"LocalSnipitCaptureLibrary-{identity}");
        bool acquired;
        try { acquired = mutex.WaitOne(TimeSpan.FromMilliseconds(500)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new IOException("The capture library is busy. Try again.");
        try
        {
            var entries = Read();
            var changed = change(entries);
            var final = entries.Where(e => !Paths.Equals(e.Path, changed.Path)).Append(changed)
                .OrderByDescending(e => e.SavedAt).Take(MaxEntries).ToArray();
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(final.Select(ToStored).ToArray());
            if (bytes.Length > MaxIndexBytes) throw new IOException("The capture library is full.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(catalogPath))!);
            string temporary = catalogPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool created = false;
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    file.Write(bytes);
                    file.Flush(true);
                }
                File.Move(temporary, catalogPath, overwrite: true);
            }
            finally { if (created) File.Delete(temporary); }
        }
        finally { mutex.ReleaseMutex(); }
    }
}
