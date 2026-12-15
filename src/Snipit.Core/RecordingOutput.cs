using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Snipit.Core;

/// <summary>Publishes a completed recording without touching an existing destination.</summary>
public sealed class RecordingOutput : IDisposable
{
    private bool _published;
    private bool _disposed;
    public string FinalPath { get; }
    public string ScratchPath { get; }
    public FileStream Stream { get; }

    public RecordingOutput(string path, bool gif, bool allowPendingDelete = false)
    {
        FinalPath = Path.GetFullPath(path);
        if (Path.Exists(FinalPath)) throw new IOException("The recording destination already exists.");
        string folder = Path.GetDirectoryName(FinalPath)!;
        Directory.CreateDirectory(folder);
        // Same volume as the final file. Open exclusively, never by truncating an
        // existing path. Keep the final name absent until encoding succeeds.
        ScratchPath = Path.Combine(folder, $".snipit-recording-{Guid.NewGuid():N}" + (gif ? ".gif" : ".mp4"));
        var share = allowPendingDelete ? FileShare.Read | FileShare.Delete : FileShare.Read;
        Stream = new FileStream(ScratchPath, FileMode.CreateNew, FileAccess.Write, share);
    }

    private bool _pendingDiscard;
    private readonly object _discardGate = new();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle ReOpenFile(SafeFileHandle original, uint access, uint share, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, ref byte disposition, uint size);

    // Address the open file object even if someone renamed or replaced its directory entry.
    public void DiscardPending()
    {
        lock (_discardGate)
        {
            if (_disposed || _pendingDiscard) return;
            _pendingDiscard = true;
            const uint deleteAccess = 0x10000;
            using var handle = ReOpenFile(Stream.SafeFileHandle, deleteAccess, 7, 0);
            byte delete = 1;
            if (handle.IsInvalid || !SetFileInformationByHandle(handle, 4, ref delete, 1))
                throw new IOException("Could not mark the pending recording for deletion.", new Win32Exception(Marshal.GetLastWin32Error()));
        }
    }

    public static async Task FinishEncodingAsync(Task encoding, TimeSpan timeout)
    {
        await encoding.WaitAsync(timeout).ConfigureAwait(false);
    }

    public void RequireContent(int frames)
    {
        Stream.Dispose();
        if (frames <= 0) throw new InvalidDataException("No frames were captured.");
        var file = new FileInfo(ScratchPath);
        if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length == 0)
            throw new InvalidDataException("The encoder returned an empty recording.");
    }

    public void Publish(int frames)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireContent(frames);
        // The non-replacing move also protects a destination created since
        // the recording started. No check-and-overwrite step at completion.
        File.Move(ScratchPath, FinalPath, overwrite: false);
        _published = true;
    }

    public void Dispose()
    {
        lock (_discardGate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Stream.Dispose();
        if (!_published && !_pendingDiscard)
        {
            try { File.Delete(ScratchPath); }
            catch (IOException) { } // A still-locked, uniquely named partial is never advertised as saved.
            catch (UnauthorizedAccessException) { }
        }
    }
}
