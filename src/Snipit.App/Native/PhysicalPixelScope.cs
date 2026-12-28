using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Snipit.Native;

/// <summary>
/// Native capture geometry must use physical screen pixels even inside a message
/// callback whose thread context was temporarily changed by the UI framework.
/// Do not keep this scope across an await, a WPF/WinForms window creation, or a
/// message pump. A ref struct confines it to synchronous code.
/// </summary>
internal readonly ref struct PhysicalPixelScope
{
    private readonly IntPtr _previous;

    public PhysicalPixelScope()
    {
        var current = NativeMethods.GetThreadDpiAwarenessContext();
        if (NativeMethods.AreDpiAwarenessContextsEqual(current, NativeMethods.DpiPerMonitorV2))
        {
            _previous = IntPtr.Zero;
            return;
        }

        _previous = NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.DpiPerMonitorV2);
        // Never continue into a capture with virtualized coordinates.
        if (_previous == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not select physical screen coordinates.");
    }

    public void Dispose()
    {
        if (_previous != IntPtr.Zero && NativeMethods.SetThreadDpiAwarenessContext(_previous) == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not restore the caller's display context.");
    }
}
