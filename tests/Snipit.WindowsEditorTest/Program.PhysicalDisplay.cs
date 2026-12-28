using System.Runtime.InteropServices;
using Snipit;
using Snipit.Core;
using Snipit.Native;

internal static partial class Program
{
    // EnumDisplaySettingsW is the independent physical-mode oracle: its DEVMODE
    // coordinates are not virtualized for the caller's DPI-awareness context.
    // Explicit offsets are the published DEVMODEW layout (Unicode, 220 bytes).
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DisplayMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(76)] public int X;
        [FieldOffset(80)] public int Y;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadDisplayMode(string device, int mode, ref DisplayMode settings);

    private static void TestPhysicalDisplayCoordinates()
    {
        // No UI, screen content, settings or cursor movement: only native display
        // geometry, a synchronous thread-local override and its restoration.
        IntPtr before = NativeMethods.GetThreadDpiAwarenessContext();
        foreach (IntPtr caller in new[] { new IntPtr(-1), new IntPtr(-2), NativeMethods.DpiPerMonitorV2 })
        {
            IntPtr previous = NativeMethods.SetThreadDpiAwarenessContext(caller);
            Require(previous != IntPtr.Zero, "Test caller DPI context could not be selected.");
            try
            {
                Require(NativeMethods.AreDpiAwarenessContextsEqual(NativeMethods.GetThreadDpiAwarenessContext(), caller),
                    "Synthetic caller context is not active.");
                using (var outer = new PhysicalPixelScope())
                {
                    Require(NativeMethods.AreDpiAwarenessContextsEqual(NativeMethods.GetThreadDpiAwarenessContext(), NativeMethods.DpiPerMonitorV2),
                        "Native coordinate operations must run in PMv2 context.");
                    using (var inner = new PhysicalPixelScope()) { }
                    Require(NativeMethods.AreDpiAwarenessContextsEqual(NativeMethods.GetThreadDpiAwarenessContext(), NativeMethods.DpiPerMonitorV2),
                        "Nested scope must keep the outer physical context.");
                }
                Require(NativeMethods.AreDpiAwarenessContextsEqual(NativeMethods.GetThreadDpiAwarenessContext(), caller),
                    "Coordinate scope must restore its exact caller's context.");
                try
                {
                    using var scope = new PhysicalPixelScope();
                    throw new InvalidOperationException("Synthetic exception");
                }
                catch (InvalidOperationException ex) when (ex.Message == "Synthetic exception") { }
                Require(NativeMethods.AreDpiAwarenessContextsEqual(NativeMethods.GetThreadDpiAwarenessContext(), caller),
                    "Coordinate scope must restore context even during failure.");

                var monitors = MonitorEnumerator.Refresh(log: false);
                Require(monitors.Count > 0, "The physical-coordinate proof needs a connected display.");
                foreach (var monitor in monitors)
                {
                    var mode = new DisplayMode { Size = (ushort)Marshal.SizeOf<DisplayMode>() };
                    Require(ReadDisplayMode(monitor.DeviceName, -1, ref mode), "Independent physical display mode is unavailable.");
                    var expected = new RectPx(mode.X, mode.Y, checked((int)mode.Width), checked((int)mode.Height));
                    Require(monitor.Bounds == expected, "Monitor rectangle differs from independent physical display mode.");
                    Require(VirtualDesktop.ResolveTarget(FullScreenTarget.Monitor(monitor.Index), monitors, 0, 0) == expected,
                        "Full-screen monitor target must retain physical pixel dimensions.");
                    var workArea = NativeMethods.WorkArea(expected);
                    Require(!workArea.IsEmpty && workArea.Intersect(expected) == workArea, "Physical work area must be contained by the physical monitor.");
                }
                var target = VirtualDesktop.ResolveTarget(FullScreenTarget.All, monitors, 0, 0);
                Require(target == VirtualDesktop.Union(monitors), "All-screen target must use the physical monitor union.");
                _ = MonitorEnumerator.CursorPos();
                Require(NativeMethods.AreDpiAwarenessContextsEqual(NativeMethods.GetThreadDpiAwarenessContext(), caller),
                    "Production monitor, work-area and cursor queries must restore caller context.");
                Console.WriteLine($"Native geometry verified with caller {caller.ToInt64()}: {monitors.Count} display(s), no capture.");
            }
            finally
            {
                Require(NativeMethods.SetThreadDpiAwarenessContext(previous) != IntPtr.Zero, "Could not restore test caller context.");
            }
        }
        Require(NativeMethods.AreDpiAwarenessContextsEqual(NativeMethods.GetThreadDpiAwarenessContext(), before),
            "The native geometry test must restore its initial awareness context.");
    }
}
