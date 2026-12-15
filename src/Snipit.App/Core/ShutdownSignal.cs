using System.Windows.Interop;
using Snipit.Native;

namespace Snipit;

/// <summary>
/// A hidden top-level window whose only job is to receive <c>WM_CLOSE</c> from outside, so Snipit
/// can shut down cleanly instead of being terminated. The same window also answers the Windows
/// session-end broadcast (<c>WM_QUERYENDSESSION</c>, then <c>WM_ENDSESSION</c>), so a logoff or
/// shutdown ends in the same clean shutdown instead of the process-exit safety net alone.
/// </summary>
/// <remarks>
/// Snipit lives entirely in the tray: at rest it owns no visible top-level window, and a
/// message-only window (<see cref="HotkeyManager"/>'s) is skipped by <c>EnumWindows</c>, which is
/// how another process finds windows to close. The installer does exactly that — when
/// <c>close_running</c> is set, CrimsonInstall posts <c>WM_CLOSE</c> to every top-level window of
/// the program it is replacing and then waits five seconds before ending the process. With no
/// window to answer, every upgrade of a running Snipit would end in that forced kill: a recording
/// in flight is lost, and <see cref="AppHost.Dispose"/> (which hands the Print Screen switch back)
/// never runs.
///
/// This window is 0×0, never shown (<c>WS_VISIBLE</c> is not set) and marked
/// <c>WS_EX_TOOLWINDOW</c>, so it stays out of the taskbar, Alt+Tab and any screen capture. It
/// still counts as top-level, so the close request arrives and turns into a normal
/// <see cref="System.Windows.Application.Shutdown"/>.
/// </remarks>
internal sealed class ShutdownSignal : IDisposable
{
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private readonly HwndSource _source;
    private readonly Action _shutdown;
    private bool _fired, _queryPending;
    private readonly Action<bool>? _sessionQuery;

    /// <summary>
    /// Creates the window. Never throws: if the window cannot be made (or the caller has no window
    /// system yet), the caller keeps working and a close request falls back to being killed.
    /// </summary>
    public static ShutdownSignal? TryCreate(Action shutdown, Action<bool>? sessionQuery = null)
    {
        try { return new ShutdownSignal(shutdown, sessionQuery); }
        catch (Exception ex)
        {
            Log.Error("Could not create the close-request window; an installer upgrade will have to terminate this process", ex);
            return null;
        }
    }

    private ShutdownSignal(Action shutdown, Action<bool>? sessionQuery)
    {
        _shutdown = shutdown;
        _sessionQuery = sessionQuery;
        var parameters = new HwndSourceParameters("SnipitCloseWindow")
        {
            // A real top-level window (no parent), but never visible and never a taskbar entry.
            WindowStyle = 0,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW,
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_QUERYENDSESSION)
        {
            if (!_fired && !_queryPending)
            {
                _queryPending = true;
                _sessionQuery?.Invoke(true);
            }
            handled = true;
            return new IntPtr(1);
        }
        if (msg == NativeMethods.WM_ENDSESSION)
        {
            if (wParam == IntPtr.Zero)
            {
                if (_queryPending && !_fired) _sessionQuery?.Invoke(false);
                _queryPending = false;
                return IntPtr.Zero;
            }
            handled = true;
            if (_fired) return IntPtr.Zero;   // one shutdown is enough; the host may already be going
            _fired = true;
            Log.Info("The Windows session is ending (logoff or shutdown); shutting down");
            _shutdown();
            return IntPtr.Zero;
        }
        if (msg != NativeMethods.WM_CLOSE) return IntPtr.Zero;
        handled = true;
        if (_fired) return IntPtr.Zero;   // one close request is enough; the host may already be going
        _fired = true;
        Log.Info("Close requested by another process (an installer upgrading over us, or taskkill)");
        _shutdown();
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
