using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
using Snipit.Native;
namespace Snipit;

/// <summary>EditorWindow — geometry part. Split from EditorWindow.cs; a pure move, no behavior change.</summary>
internal sealed partial class EditorWindow
{
    // ---- window geometry (physical px, validated against monitors) -----------------------------

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (_prefs.EditorBounds is { Length: 4 } b)
        {
            var saved = new RectPx(b[0], b[1], b[2], b[3]);
            bool visible = MonitorEnumerator.Current.Any(m => m.Bounds.Intersect(saved).Width >= 100 && m.Bounds.Intersect(saved).Height >= 50);
            if (visible && saved.Width >= 300 && saved.Height >= 200)
                NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, saved.X, saved.Y, saved.Width, saved.Height, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
        if (_prefs.EditorMaximized) WindowState = WindowState.Maximized;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // Per-monitor v2: moving the window to a display with another scale must re-fit, not
        // leave the capture at the previous display's zoom.
        // The stage is sized in device-independent units, so a new display scale changes its
        // size (and the annotation layer's scale) as well as the zoom that fits it.
        _viewport.SetDisplayScale(newDpi.DpiScaleX);
        _viewport.SetImage(_session.Width, _session.Height, _session.BaseBitmap.DpiX);
        ApplyAnnotationScale();
        _annotation.GripSize = GripPixels();
        RefreshShapes();
        _refitOnResize = true;
        UpdateZoomLabel();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        _prefs.EditorMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal && NativeMethods.GetWindowRect(hwnd, out var r))
            _prefs.EditorBounds = new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top };
        try { _persist(); } catch (Exception ex) { Log.Warn("Could not persist viewer geometry: " + ex.Message); }
    }

}
