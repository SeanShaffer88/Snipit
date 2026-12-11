using System.Runtime.InteropServices;

namespace Snipit.Native;

internal static class InteractiveDesktop
{
    private const int UoiIo = 6, WtsConnectionState = 8, CurrentSession = -1, WtsActive = 0;

    /// <summary>Refuse disconnected sessions and desktops that do not now receive input.</summary>
    internal static bool CanCapture()
    {
        if (!WTSQuerySessionInformationW(0, CurrentSession, WtsConnectionState, out var buffer, out uint size))
            return false;
        try
        {
            if (buffer == 0 || size < sizeof(int) || Marshal.ReadInt32(buffer) != WtsActive)
                return false;
            nint desktop = GetThreadDesktop(GetCurrentThreadId());
            return desktop != 0 && GetUserObjectInformationW(desktop, UoiIo, out int active, sizeof(int), out _) && active != 0;
        }
        finally { if (buffer != 0) WTSFreeMemory(buffer); }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetUserObjectInformationW(nint handle, int index, out int info, uint length, out uint needed);
    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern bool WTSQuerySessionInformationW(nint server, int session, int kind, out nint buffer, out uint size);
    [DllImport("wtsapi32.dll", ExactSpelling = true)] private static extern void WTSFreeMemory(nint buffer);
}
