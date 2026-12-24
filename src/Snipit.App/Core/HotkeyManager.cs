using System.Windows.Interop;
using System.Windows.Threading;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>Owns the one registered capture shortcut and receives only its own WM_HOTKEY.</summary>
internal sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly DispatcherTimer _timer;
    public HotkeySession Session { get; } = new();
    public string? OverrideWarning { get; private set; }
    public bool HasIssue => OverrideWarning is not null || Session.Delivery is
        HotkeyDelivery.RegistrationFailed or HotkeyDelivery.TimedOut or HotkeyDelivery.CleanupRequired;

    public void SetOverrideWarning(string? warning)
    {
        OverrideWarning = warning;
        Publish();
    }
    public event Action? HotkeyPressed;
    public event Action? StatusChanged;
    public event Action? DisplayChanged;

    public HotkeyManager()
    {
        var p = new HwndSourceParameters("SnipitMessageWindow") { ParentWindow = NativeMethods.HWND_MESSAGE, Width = 0, Height = 0 };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) =>
        {
            Session.Tick(Environment.TickCount64);
            if (Session.Delivery != HotkeyDelivery.Testing) Publish();
        };
    }

    public int? Register(CaptureHotkey choice)
    {
        CancelTest();
        int? error = Session.Bind(choice, RegisterNative, UnregisterNative);
        if (error.HasValue) Log.Warn($"RegisterHotKey({choice.Name}) failed, error {error}");
        Publish();
        return error;
    }

    private int? RegisterNative(int id, CaptureHotkey choice)
    {
        if (NativeMethods.RegisterHotKey(_source.Handle, id, choice.Modifiers | NativeMethods.MOD_NOREPEAT, choice.VirtualKey))
            return null;
        return System.Runtime.InteropServices.Marshal.GetLastWin32Error();
    }

    public int? Retry(CaptureHotkey choice)
    {
        int? error = Session.Retry(choice, RegisterNative, UnregisterNative);
        if (error.HasValue) Log.Warn($"RetryHotkey({choice.Name}) failed, error {error}");
        Publish();
        return error;
    }

    private bool UnregisterNative(int id)
    {
        if (NativeMethods.UnregisterHotKey(_source.Handle, id)) return true;
        int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        if (HotkeySession.ReleaseConfirmed(false, error)) return true;
        Log.Warn($"UnregisterHotKey failed for owned ID {id}, error {error}");
        return false;
    }

    public bool Release()
    {
        bool released = Session.HandBack(UnregisterNative);
        Publish();
        return released;
    }

    public void BeginTest()
    {
        if (Session.BeginTest(Environment.TickCount64))
        {
            _timer.Start();
            Publish();
        }
    }

    public void InterruptTest()
    {
        if (Session.DiagnosticActive && Session.Delivery == HotkeyDelivery.Testing)
        {
            Session.InterruptTest(Environment.TickCount64);
            Publish();
        }
    }

    public void CancelByUser()
    {
        if (Session.DiagnosticActive && Session.Delivery == HotkeyDelivery.Testing)
        {
            Session.CancelByUser();
            Publish();
        }
    }

    public void CancelTest()
    {
        if (Session.DiagnosticActive)
        {
            Session.CancelTest();
            Publish();
        }
    }

    private void Publish()
    {
        if (Session.Delivery != HotkeyDelivery.Testing) _timer.Stop();
        StatusChanged?.Invoke();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            handled = true;
            uint chord = unchecked((uint)lParam.ToInt64());
            if (Session.CleanupId.HasValue || Session.ActiveId != wParam.ToInt32() ||
                (chord & 0xffff & ~NativeMethods.MOD_NOREPEAT) != Session.Choice.Modifiers ||
                (chord >> 16) != Session.Choice.VirtualKey) return IntPtr.Zero;
            if (Session.Receive(Environment.TickCount64)) Publish();
            else HotkeyPressed?.Invoke();
        }
        else if (msg == NativeMethods.WM_DISPLAYCHANGE)
        {
            MonitorEnumerator.Refresh();
            DisplayChanged?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _timer.Stop();
        // Try each known registration independently even if the other release fails.
        if (Session.CleanupId is int extra) UnregisterNative(extra);
        if (Session.ActiveId is int active) UnregisterNative(active);
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
