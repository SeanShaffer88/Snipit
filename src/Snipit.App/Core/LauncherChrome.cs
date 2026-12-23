using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>Shared native placement and styling for the two transient launch surfaces.</summary>
internal static class LauncherChrome
{
    internal static Brush BrushOf(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    private static bool Contrast => SystemParameters.HighContrast;
    internal static Brush Surface => Contrast ? SystemColors.WindowBrush : BrushOf("#20242A");
    internal static Brush Raised => Contrast ? SystemColors.WindowBrush : BrushOf("#292E35");
    internal static Brush Text => Contrast ? SystemColors.WindowTextBrush : BrushOf("#F2F4F7");
    internal static Brush Muted => Contrast ? SystemColors.WindowTextBrush : BrushOf("#B5BCC7");
    internal static Brush Edge => Contrast ? SystemColors.WindowTextBrush : BrushOf("#3B424C");
    internal static Brush Focus => Contrast ? SystemColors.HighlightBrush : BrushOf("#91C6FF");
    internal static Brush Selection => Contrast ? SystemColors.HighlightBrush : BrushOf("#285789");
    internal static Brush SelectionText => Contrast ? SystemColors.HighlightTextBrush : BrushOf("#FFFFFF");
    internal static Brush Capture => Contrast ? SystemColors.HighlightBrush : BrushOf("#246DCA");

    internal static FrameworkElement Icon(string glyph, double size, Brush? foreground = null)
    {
        var ink = foreground ?? Text;
        // Reuse the app's own dashed region and window-outline vectors. The
        // font's nearest alternatives look like filmstrips and external links.
        if (glyph is "\uE7C4" or "\uE8A7")
        {
            var vector = (FrameworkElement)ModeBarIcons.Create(glyph == "\uE7C4" ? ModeBarIcon.Region : ModeBarIcon.Window, ink);
            vector.Width = size; vector.Height = size;
            vector.HorizontalAlignment = HorizontalAlignment.Center;
            vector.VerticalAlignment = VerticalAlignment.Center;
            vector.IsHitTestVisible = false;
            return vector;
        }
        return new TextBlock
        {
            Text = glyph, FontSize = size, FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Foreground = ink, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
        };
    }

    internal static void SetIconInk(DependencyObject icon, Brush ink)
    {
        if (icon is TextBlock text) text.Foreground = ink;
        if (icon is Shape shape)
        {
            if (shape.Stroke is not null) shape.Stroke = ink;
            if (shape.Fill is not null) shape.Fill = ink;
        }
        foreach (var child in LogicalTreeHelper.GetChildren(icon).OfType<DependencyObject>())
            SetIconInk(child, ink);
    }

    /// <summary>Small quiet custom scrollbar; Windows high contrast retains the native system control.</summary>
    internal static Style PaletteScrollBarStyle() => (Style)System.Windows.Markup.XamlReader.Parse("""
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="{x:Type ScrollBar}">
          <Setter Property="Width" Value="8"/>
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="{x:Type ScrollBar}">
                <Border Background="#20242A" CornerRadius="4">
                  <Track x:Name="PART_Track" Orientation="Vertical" IsDirectionReversed="True">
                    <Track.DecreaseRepeatButton>
                      <RepeatButton Command="ScrollBar.PageUpCommand" Focusable="False">
                        <RepeatButton.Template>
                          <ControlTemplate TargetType="{x:Type RepeatButton}"><Border Background="Transparent"/></ControlTemplate>
                        </RepeatButton.Template>
                      </RepeatButton>
                    </Track.DecreaseRepeatButton>
                    <Track.Thumb>
                      <Thumb MinHeight="20">
                        <Thumb.Template>
                          <ControlTemplate TargetType="{x:Type Thumb}"><Border Background="#535E6C" CornerRadius="4" Margin="3,0,3,0"/></ControlTemplate>
                        </Thumb.Template>
                      </Thumb>
                    </Track.Thumb>
                    <Track.IncreaseRepeatButton>
                      <RepeatButton Command="ScrollBar.PageDownCommand" Focusable="False">
                        <RepeatButton.Template>
                          <ControlTemplate TargetType="{x:Type RepeatButton}"><Border Background="Transparent"/></ControlTemplate>
                        </RepeatButton.Template>
                      </RepeatButton>
                    </Track.IncreaseRepeatButton>
                  </Track>
                </Border>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Style>
        """);
    internal static ControlTemplate ContentButtonTemplate()
    {
        // No transparent rectangular border: a wedge's area is the actual filled shape.
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Stretch);
        return new ControlTemplate(typeof(Button)) { VisualTree = content };
    }

    internal static Style RoundedButtonStyle()
    {
        var root = new FrameworkElementFactory(typeof(Border));
        root.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
        root.SetBinding(Border.BackgroundProperty, new Binding(nameof(Control.Background)) { RelativeSource = RelativeSource.TemplatedParent });
        root.SetBinding(Border.BorderBrushProperty, new Binding(nameof(Control.BorderBrush)) { RelativeSource = RelativeSource.TemplatedParent });
        root.SetBinding(Border.BorderThicknessProperty, new Binding(nameof(Control.BorderThickness)) { RelativeSource = RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        root.AppendChild(content);
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Button)) { VisualTree = root }));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Raised));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Edge));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        foreach (var prop in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
        {
            var trigger = new Trigger { Property = prop, Value = true };
            trigger.Setters.Add(new Setter(Control.BackgroundProperty, Selection));
            trigger.Setters.Add(new Setter(Control.ForegroundProperty, SelectionText));
            trigger.Setters.Add(new Setter(Control.BorderBrushProperty, Focus));
            trigger.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(2)));
            style.Triggers.Add(trigger);
        }
        return style;
    }

    internal static void Place(Window window, RectPx pixels, double monitorScale)
    {
        window.Width = pixels.Width / monitorScale;
        window.Height = pixels.Height / monitorScale;
        // Native SetWindowPos is authoritative; WPF coordinates alone are wrong when
        // the destination has a different DPI or negative desktop coordinates.
        window.Left = pixels.X / monitorScale;
        window.Top = pixels.Y / monitorScale;
        void Apply()
        {
            if (!window.IsLoaded && PresentationSource.FromVisual(window) is null) return;
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
                NativeMethods.SetWindowPos(handle, IntPtr.Zero, pixels.X, pixels.Y, pixels.Width, pixels.Height,
                    NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            Apply();
            NativeMethods.SetWindowDisplayAffinity(handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        };
        window.Loaded += (_, _) => Apply();
        window.DpiChanged += (_, _) => window.Dispatcher.BeginInvoke(() => { if (window.IsVisible) Apply(); });
    }
}
