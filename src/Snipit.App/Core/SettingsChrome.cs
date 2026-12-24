using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Snipit;

/// <summary>Settings-only colors and selection styles. High Contrast uses standard WPF controls.</summary>
internal sealed class SettingsChrome
{
    private readonly CompanionPalette _palette;
    public SettingsChrome(string? theme, string? accent)
    {
        _palette = new(theme, accent);
        NavigationItemStyle = MakeNavigationStyle();
        ButtonStyle = MakeButtonStyle(false);
        PrimaryButtonStyle = MakeButtonStyle(true);
    }

    public Brush Background => _palette.Background;
    public Brush Panel => _palette.Raised;
    public Brush Rail => _palette.Surface;
    public Brush Edge => _palette.Edge;
    public Brush Ink => _palette.Text;
    public Brush Muted => _palette.Muted;
    public Brush Accent => _palette.Focus;
    public Brush Selected => _palette.Selection;
    public Brush Action => _palette.Capture;
    public Brush ActionInk => _palette.SelectionText;
    public Brush Danger => _palette.Danger;
    public Brush Hover => _palette.Hover;
    public Brush Pressed => _palette.Pressed;
    public Brush Disabled => _palette.Disabled;
    public Style NavigationItemStyle { get; }
    public Style ButtonStyle { get; }
    public Style PrimaryButtonStyle { get; }

    private Style MakeNavigationStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, MakeTemplate(typeof(ListBoxItem), HorizontalAlignment.Left)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 5, 6)));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 2)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Ink));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        AddTrigger(style, UIElement.IsMouseOverProperty, (Control.BackgroundProperty, Hover));
        AddTrigger(style, ListBoxItem.IsSelectedProperty,
            (Control.BackgroundProperty, Selected), (Control.ForegroundProperty, ActionInk), (Control.FontWeightProperty, FontWeights.SemiBold));
        AddTrigger(style, UIElement.IsKeyboardFocusWithinProperty, (Control.BorderBrushProperty, Accent));
        return style;
    }

    private Style MakeButtonStyle(bool primary)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, MakeTemplate(typeof(Button), HorizontalAlignment.Center)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 4, 12, 4)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, primary ? Action : Panel));
        style.Setters.Add(new Setter(Control.ForegroundProperty, primary ? ActionInk : Ink));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, primary ? Accent : Edge));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        AddTrigger(style, UIElement.IsMouseOverProperty, (Control.BackgroundProperty, primary ? Action : Hover));
        AddTrigger(style, ButtonBase.IsPressedProperty, (Control.BackgroundProperty, primary ? Action : Pressed));
        AddTrigger(style, UIElement.IsKeyboardFocusedProperty, (Control.BorderBrushProperty, primary ? ActionInk : Accent), (Control.BorderThicknessProperty, new Thickness(2)));
        AddTrigger(style, UIElement.IsEnabledProperty, false, (Control.ForegroundProperty, Disabled));
        return style;
    }

    private static ControlTemplate MakeTemplate(Type type, HorizontalAlignment alignment)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, alignment);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        return new ControlTemplate(type) { VisualTree = border };
    }

    private static void AddTrigger(Style style, DependencyProperty property, params (DependencyProperty Property, object Value)[] values)
    {
        AddTrigger(style, property, true, values);
    }

    private static void AddTrigger(Style style, DependencyProperty property, bool enabled, params (DependencyProperty Property, object Value)[] values)
    {
        var trigger = new Trigger { Property = property, Value = enabled };
        foreach (var pair in values) trigger.Setters.Add(new Setter(pair.Property, pair.Value));
        style.Triggers.Add(trigger);
    }
}
