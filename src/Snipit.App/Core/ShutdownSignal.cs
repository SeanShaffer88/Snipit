using System.Runtime.InteropServices;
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
/// The window is a hidden, real top-level HWND (not a message-only window).
/// The standard MSI uses a dedicated registered message to request a close only
/// while the host is idle. Busy work returns a refusal without exiting. Plain
/// WM_CLOSE remains available for older tools and ordinary shutdown requests;
/// the MSI must not forcibly terminate an uncertain or busy process.
/// </remarks>
internal sealed class ShutdownSignal : IDisposable
{
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private readonly HwndSource _source;
    private readonly Action _shutdown;
    private readonly Func<bool> _tryUpgradeClose;
    private readonly uint _upgradeMessage;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    private bool _fired;

    /// <summary>
    /// Creates the window. Never throws: if the window cannot be made (or the caller has no window
    /// system yet), the caller keeps working and an upgrade must be retried after manual exit.
    /// </summary>
    public static ShutdownSignal? TryCreate(Action shutdown, Func<bool> tryUpgradeClose)
    {
        try { return new ShutdownSignal(shutdown, tryUpgradeClose); }
        catch (Exception ex)
        {
            Log.Error("Could not create the close-request window; an installer upgrade must ask you to close it manually", ex);
            return null;
        }
    }

    private ShutdownSignal(Action shutdown, Func<bool> tryUpgradeClose)
    {
        _shutdown = shutdown;
        _tryUpgradeClose = tryUpgradeClose;
        _upgradeMessage = RegisterWindowMessage("Snipit.MsiUpgrade.Close.1");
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
        if (_upgradeMessage != 0 && (uint)msg == _upgradeMessage)
        {
            handled = true;
            // Called synchronously on the dispatcher owning the tray and all
            // command state. A busy refusal does not initiate shutdown.
            if (_fired) return new IntPtr(2);
            if (!_tryUpgradeClose()) return new IntPtr(2);
            _fired = true;
            return new IntPtr(1);
        }
        if (msg == NativeMethods.WM_QUERYENDSESSION)
        {
            // Windows asks before it ends the session. The answer is always
            // yes; the real work runs on WM_ENDSESSION.
            handled = true;
            return new IntPtr(1);
        }
        if (msg == NativeMethods.WM_ENDSESSION)
        {
            if (wParam == IntPtr.Zero) return IntPtr.Zero;   // the end was called off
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
