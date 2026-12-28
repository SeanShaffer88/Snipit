using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Snipit.Core;

namespace Snipit;

/// <summary>Immutable palette per launcher or Settings window. Theme choices are application-local;
/// System reads Windows app appearance at open, and High Contrast always takes precedence.</summary>
internal sealed class CompanionPalette
{
    public Brush Background { get; }
    public Brush Surface { get; }
    public Brush Raised { get; }
    public Brush Text { get; }
    public Brush Muted { get; }
    public Brush Edge { get; }
    public Brush Focus { get; }
    public Brush Selection { get; }
    public Brush SelectionText { get; }
    public Brush Capture { get; }
    public Brush Danger { get; }
    public Brush Hover { get; }
    public Brush Pressed { get; }
    public Brush Disabled { get; }

    public CompanionPalette(string? theme, string? accent)
    {
        if (SystemParameters.HighContrast)
        {
            Background = Surface = Raised = SystemColors.WindowBrush;
            Text = Muted = Edge = Danger = SystemColors.WindowTextBrush;
            Focus = Selection = Capture = Hover = Pressed = SystemColors.HighlightBrush;
            SelectionText = SystemColors.HighlightTextBrush;
            Disabled = SystemColors.GrayTextBrush;
            return;
        }
        bool light = LauncherAppearance.Theme(theme) switch
        {
            LauncherAppearance.Light => true,
            LauncherAppearance.System => WindowsLight(),
            _ => false,
        };
        var (fill, tint) = LauncherAppearance.Accent(accent) switch
        {
            LauncherAppearance.Cyan => ("#006273", "#8FE7F2"),
            LauncherAppearance.Violet => ("#6544A5", "#C9B7FF"),
            LauncherAppearance.Green => ("#276B40", "#9DE8B8"),
            LauncherAppearance.Amber => ("#875000", "#FFD18C"),
            _ => ("#2458A1", "#99C4FF"),
        };
        Background = B(light ? "#E6EAF0" : "#15181C");
        Surface = B(light ? "#F3F5F8" : "#1B1F24");
        Raised = B(light ? "#FFFFFF" : "#252A31");
        Text = B(light ? "#20262D" : "#F0F3F7");
        Muted = B(light ? "#515D69" : "#B3BDC8");
        Edge = B(light ? "#7B8794" : "#6E7B88");
        Hover = B(light ? "#E0E8F0" : "#323B45");
        Pressed = B(light ? "#D7E1EB" : "#3A444F");
        Disabled = B(light ? "#65717D" : "#A2AAB4");
        Danger = B(light ? "#A32635" : "#FFB0B7");
        Focus = B(light ? fill : tint);
        Selection = Capture = B(fill);
        SelectionText = Brushes.White;
    }

    private static bool WindowsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        { return false; }
    }

    internal static Brush B(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
