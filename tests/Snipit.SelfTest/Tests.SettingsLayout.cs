using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    internal static void SettingsLayout()
    {
        Area("SettingsLayoutPolicy");
        // 13 widths x 5 heights x warning on/off: the exact policy envelope,
        // including both sides of every horizontal transition.
        double[] widths = [320, 463.9, 464, 500, 600, 611.9, 612, 640, 743.9, 744, 800, 900, 1000];
        double[] heights = [240, 280, 320, 480, 680];
        foreach (double width in widths)
        foreach (double height in heights)
        foreach (bool showWarning in new[] { false, true })
        {
            var layout = SettingsLayoutPolicy.Calculate(width, height, showWarning);
            bool rail = width >= 612;
            double expectedInner = width - (rail ? 148 : 0) - 72;
            double available = height - 60 - (rail ? 0 : 44) - 54;
            double expectedWarning = showWarning ? Math.Min(80, Math.Max(24, available - 96)) : 0;
            Check(layout.ClientWidth == width && layout.ClientHeight == height && !layout.BelowMinimumClient
                && layout.HasRail == rail && Math.Abs(layout.InnerWidth - expectedInner) < 1e-9
                && layout.InlineRows == (expectedInner >= 392) && layout.PairedRadial == (rail && expectedInner >= 524)
                && layout.Header == 60 && layout.Footer == 54 && layout.Navigation == (rail ? 0 : 44)
                && layout.Warning == expectedWarning && layout.Viewport == available - expectedWarning
                && layout.Viewport >= 0
                && Math.Abs(layout.Header + layout.Navigation + layout.Footer + layout.Warning + layout.Viewport - height) < 1e-9
                && layout.PreviewWidth <= layout.InnerWidth && layout.AssignmentWidth <= layout.InnerWidth
                && (!layout.PairedRadial || layout.PreviewWidth + 16 + layout.AssignmentWidth <= layout.InnerWidth),
                $"client {width} x {height}, warning {showWarning}: correct mode and bounded budget");
        }

        Check(SettingsLayoutPolicy.Calculate(463.99, 480, false) is { HasRail: false, InlineRows: false }
            && SettingsLayoutPolicy.Calculate(464, 480, false) is { HasRail: false, InlineRows: true },
            "compact rows switch at client width 464");
        Check(SettingsLayoutPolicy.Calculate(611.99, 480, false) is { HasRail: false, InlineRows: true }
            && SettingsLayoutPolicy.Calculate(612, 480, false) is { HasRail: true, InlineRows: true, InnerWidth: 392 },
            "rail begins at 612 without losing inline row fit");
        Check(SettingsLayoutPolicy.Calculate(743.99, 480, false) is { HasRail: true, PairedRadial: false }
            && SettingsLayoutPolicy.Calculate(744, 480, false) is { HasRail: true, PairedRadial: true, InnerWidth: 524 },
            "radial pairing begins at 744 with exactly 240 + 16 + 268 available");
        Check(SettingsLayoutPolicy.Calculate(320, 240, true) is
            { InnerWidth: 248, AssignmentWidth: 248, Warning: 24, Viewport: 58 },
            "smallest measured compact client stacks and clips warning budget without claiming 96 DIP viewport");
        Check(SettingsLayoutPolicy.Calculate(612, 234, true) is { Warning: 24, Viewport: 96 }
            && SettingsLayoutPolicy.Calculate(612, 235, true) is { Warning: 25, Viewport: 96 }
            && SettingsLayoutPolicy.Calculate(612, 290, true) is { Warning: 80, Viewport: 96 }
            && SettingsLayoutPolicy.Calculate(612, 291, true) is { Warning: 80, Viewport: 97 },
            "warning grows between 24 and 80, then releases space to viewport");
        Check(SettingsLayoutPolicy.Calculate(611, 278, true) is { Navigation: 44, Warning: 24, Viewport: 96 }
            && SettingsLayoutPolicy.Calculate(611, 334, true) is { Navigation: 44, Warning: 80, Viewport: 96 },
            "compact warning thresholds include the separate navigation row");

        // Startup/minimized/unmeasured/extremely constrained clients must not
        // advertise imaginary space or throw. This is not a native fit claim.
        foreach (double width in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity, -1, 0, 1, 71.5, 319.99 })
        foreach (double height in new[] { double.NaN, double.PositiveInfinity, -1, 0, 10, 53.9, 54, 100, 157, 158, 170, 239.99 })
        foreach (bool warning in new[] { false, true })
        {
            var layout = SettingsLayoutPolicy.Calculate(width, height, warning);
            Check(layout.BelowMinimumClient && !layout.HasRail && !layout.PairedRadial
                && double.IsFinite(layout.ClientWidth) && double.IsFinite(layout.ClientHeight)
                && layout.InnerWidth >= 0 && layout.InnerWidth <= layout.ClientWidth
                && layout.Header >= 0 && layout.Navigation >= 0 && layout.Footer >= 0
                && layout.Warning >= 0 && layout.Viewport >= 0
                && Math.Abs(layout.Header + layout.Navigation + layout.Footer + layout.Warning + layout.Viewport - layout.ClientHeight) < 1e-9
                && layout.Footer == Math.Min(54, layout.ClientHeight)
                && (!warning ? layout.Warning == 0 : layout.Warning <= 80),
                $"constrained/unmeasured {width} x {height}, warning {warning}: nonnegative finite budget");
        }
        Check(SettingsLayoutPolicy.Calculate(1200, 900, true) is
            { HasRail: true, InlineRows: true, PairedRadial: true, BelowMinimumClient: false, Warning: 80, Viewport: 706 },
            "larger clients retain exact chrome and grow viewport without an artificial maximum");
    }
}
