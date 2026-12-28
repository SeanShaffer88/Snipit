using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Snipit;

/// <summary>Private, non-replacing FFmpeg output. Never deletes an unverified pathname.</summary>
internal sealed class RecordingMuxScratch : IDisposable
{
    private const uint ReadAttributes = 0x80, ReadData = 0x80000000, Delete = 0x10000;
    private const uint ShareRead = 1, ShareWrite = 2, OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
    private readonly List<SafeFileHandle> _directories = [];
    private Identity _directoryIdentity;
    private Identity? _outputIdentity;
    public string DirectoryPath { get; }
    public string OutputPath { get; }

    public RecordingMuxScratch()
    {
        // .NET creates this random directory exclusively, not by reusing a
        // predictable path. Refuse linked ancestors before giving it to FFmpeg.
        try
        {
            string tempRoot = Path.GetFullPath(Path.GetTempPath());
            var ancestors = new Stack<string>();
            for (DirectoryInfo? current = new(tempRoot); current != null; current = current.Parent)
                ancestors.Push(current.FullName);
            foreach (string parent in ancestors)
            {
                SafeFileHandle handle = Open(parent, ReadAttributes, ShareRead | ShareWrite);
                _directories.Add(handle);
                _ = Inspect(handle, directory: true);
            }
            DirectoryPath = Directory.CreateTempSubdirectory("snipit-mux-").FullName;
            if (!string.Equals(Path.GetDirectoryName(DirectoryPath), Path.TrimEndingDirectorySeparator(tempRoot), StringComparison.OrdinalIgnoreCase))
                throw new IOException("The mux scratch parent changed unexpectedly.");
            OutputPath = Path.Combine(DirectoryPath, "result.mp4");
            SafeFileHandle child = Open(DirectoryPath, ReadAttributes, ShareRead | ShareWrite);
            _directories.Add(child);
            _directoryIdentity = Inspect(child, directory: true);
            RequireAbsent();
        }
        catch
        {
            ReleaseDirectories();
            // Ownership could not be proved; do not remove a pathname.
            throw;
        }
    }

    public void RequireAbsent()
    {
        // File.GetAttributes distinguishes missing from inaccessible. File.Exists
        // would turn access failures into false and admit an uncertain path.
        try { _ = File.GetAttributes(OutputPath); }
        catch (FileNotFoundException) { return; }
        throw new IOException("Audio mux output already exists.");
    }

    public FileStream OpenCompleted()
    {
        SafeFileHandle handle = Open(OutputPath, ReadData, ShareRead);
        try
        {
            var identity = Inspect(handle, directory: false);
            var stream = new FileStream(handle, FileAccess.Read);
            if (stream.Length == 0) { stream.Dispose(); throw new InvalidDataException("Audio mux returned an empty file."); }
            _outputIdentity = identity;
            return stream;
        }
        catch { handle.Dispose(); throw; }
    }

    public void Dispose()
    {
        // No path cleanup after process failure/cancellation unless an ordinary,
        // single-link file from a completed process was actually admitted.
        if (_outputIdentity is { } output) DeleteExact(OutputPath, output, directory: false);
        // Keep all ancestor handles until the child is no longer in use.
        if (_directories.Count > 0)
        {
            _directories[^1].Dispose();
            _directories.RemoveAt(_directories.Count - 1);
            DeleteExact(DirectoryPath, _directoryIdentity, directory: true);
        }
        ReleaseDirectories();
    }

    private void ReleaseDirectories()
    {
        foreach (var handle in _directories) handle.Dispose();
        _directories.Clear();
    }

    private static void DeleteExact(string path, Identity expected, bool directory)
    {
        try
        {
            using var handle = Open(path, ReadAttributes | Delete, ShareRead | ShareWrite);
            if (Inspect(handle, directory) != expected) return;
            // Deletion applies to the verified object, not a subsequently
            // swapped path. A nonempty directory refuses this operation.
            byte disposition = 1;
            if (!SetFileInformationByHandle(handle, 4, ref disposition, 1))
                Log.Debug("Mux scratch cleanup could not confirm deletion.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        { Log.Debug("Mux scratch cleanup was not admitted: " + ex.Message); }
    }

    private static SafeFileHandle Open(string path, uint access, uint sharing)
    {
        var handle = CreateFileW(path, access, sharing, IntPtr.Zero, OpenExisting,
            BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error);
        }
        return handle;
    }

    private static Identity Inspect(SafeFileHandle handle, bool directory)
    {
        if (!GetFileInformationByHandle(handle, out var info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var attributes = (FileAttributes)info.Attributes;
        if ((attributes & FileAttributes.ReparsePoint) != 0
            || ((attributes & FileAttributes.Directory) != 0) != directory
            || (!directory && info.LinkCount != 1))
            throw new IOException("Audio mux scratch is not an ordinary unlinked object.");
        return new Identity(info.Volume, info.IndexHigh, info.IndexLow);
    }

    private readonly record struct Identity(uint Volume, uint IndexHigh, uint IndexLow);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh,
            Volume, SizeHigh, SizeLow, LinkCount, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref byte value, uint size);
}
