namespace Snipit.Core;

/// <summary>
/// Pure Settings geometry in client device-independent pixels (DIPs). This
/// budgets space for the proposed adaptive layout, not native text measurement.
/// No window, preference, or DPI-awareness state is read or changed here.
/// </summary>
public static class SettingsLayoutPolicy
{
    public const double RailWidth = 148;
    public const double Gap = 16;
    public const double Margin = 16;
    public const double ScrollbarWidth = 16;
    public const double CardPadding = 12;
    public const double LabelWidth = 156;
    public const double FieldWidth = 224;
    public const double RowGap = 12;
    public const double RadialPreviewWidth = 240;
    public const double RadialAssignmentWidth = 268;
    public const double HeaderHeight = 60;
    public const double CompactNavigationHeight = 44;
    public const double FooterHeight = 54;
    public const double RailThreshold = 612;
    public const double MinimumClientWidth = 320;
    public const double MinimumClientHeight = 240;
    public const double MinimumWarningHeight = 24;
    public const double MaximumWarningHeight = 80;
    public const double PreferredViewportHeight = 96;

    public const double InlineRowThreshold = LabelWidth + RowGap + FieldWidth;
    public const double PairedRadialThreshold = RadialPreviewWidth + Gap + RadialAssignmentWidth;

    public readonly record struct Layout(
        double ClientWidth,
        double ClientHeight,
        bool HasRail,
        double InnerWidth,
        bool InlineRows,
        bool PairedRadial,
        double Header,
        double Navigation,
        double Footer,
        double Warning,
        double Viewport,
        bool BelowMinimumClient)
    {
        // Even a stacked section may be narrower than its preferred controls.
        // The host must use bounded width and wrap/scroll content as needed.
        public double PreviewWidth => Math.Min(RadialPreviewWidth, InnerWidth);
        public double AssignmentWidth => Math.Min(RadialAssignmentWidth, InnerWidth);
    }

    /// <summary>
    /// Invalid/unmeasured dimensions are zero, not substituted with a larger
    /// viewport. Extremely short clients get finite nonnegative budgets and
    /// preserve the footer first; BelowMinimumClient warns the caller that
    /// fixed chrome or readable content cannot be guaranteed. The WPF host
    /// must enforce its measured minimums and scrolling, not infer native fit.
    /// </summary>
    public static Layout Calculate(double clientWidth, double clientHeight, bool showWarning)
    {
        double width = FiniteExtent(clientWidth);
        double height = FiniteExtent(clientHeight);
        bool hasRail = width >= RailThreshold;
        double inner = Math.Max(0, width - (hasRail ? RailWidth : 0) - 2 * Margin - ScrollbarWidth - 2 * CardPadding);

        // On a normal client these are the exact designed heights. For
        // impossible sizes (e.g. during startup/minimize), never over-budget.
        double footer = Math.Min(FooterHeight, height);
        double header = Math.Min(HeaderHeight, height - footer);
        double navigation = hasRail ? 0 : Math.Min(CompactNavigationHeight, height - footer - header);
        double remaining = Math.Max(0, height - footer - header - navigation);
        double warning = showWarning
            ? Math.Min(remaining, Math.Min(MaximumWarningHeight, Math.Max(MinimumWarningHeight, remaining - PreferredViewportHeight)))
            : 0;
        return new Layout(width, height, hasRail, inner, inner >= InlineRowThreshold,
            hasRail && inner >= PairedRadialThreshold, header, navigation, footer,
            warning, remaining - warning, width < MinimumClientWidth || height < MinimumClientHeight);
    }

    private static double FiniteExtent(double value) => double.IsFinite(value) && value > 0 ? value : 0;
}
