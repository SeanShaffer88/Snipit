using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Snipit.Core;

namespace Snipit;

/// <summary>One ring geometry for the live launcher and its noninteractive Settings preview.</summary>
internal static class RadialRingVisual
{
    public static Canvas Build(IReadOnlyList<LauncherAction> slots, RadialMetrics metrics, LauncherChrome chrome,
        Action<Button, LauncherAction>? configure)
    {
        int count = slots.Count - 1;
        var center = new Point(metrics.Center, metrics.Center);
        var canvas = new Canvas { Width = metrics.Diameter, Height = metrics.SurfaceHeight };
        var disc = new Ellipse
        {
            Width = metrics.Diameter - 2, Height = metrics.Diameter - 2, Fill = chrome.Surface,
            Stroke = chrome.Edge, StrokeThickness = 1, IsHitTestVisible = false,
        };
        Canvas.SetLeft(disc, 1); Canvas.SetTop(disc, 1); canvas.Children.Add(disc);

        AddShape(canvas, slots[0], new EllipseGeometry(center, 44, 44), center, true, metrics, chrome, configure);
        for (int n = 0; n < count; n++)
        {
            double angle = RadialLayout.Angle(n, count);
            double half = 180d / count - 0.4; // Keep a visible gap; each sector retains its own hit shape.
            AddShape(canvas, slots[n + 1], Sector(center, metrics, angle - half, angle + half),
                At(center, angle, metrics.LabelRadius), false, metrics, chrome, configure);
        }

        var settingsAction = LauncherActions.Primary.Single(a => a.Id == CommandIds.AppSettings);
        var caption = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var icon = chrome.Icon(settingsAction.Glyph, 17); icon.Tag = "keep";
        var label = new TextBlock { Text = "Settings", Margin = new Thickness(7, 0, 0, 0), FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center, Foreground = chrome.Text, Tag = "keep" };
        caption.Children.Add(icon); caption.Children.Add(label);
        FrameworkElement settings;
        if (configure is null)
        {
            settings = new Border { Width = 124, Height = 33, Background = chrome.Raised,
                BorderBrush = chrome.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15),
                Child = caption, IsHitTestVisible = false };
        }
        else
        {
            var button = new Button { Width = 124, Height = 33, Style = chrome.RoundedButtonStyle(), Content = caption };
            void Refresh()
            {
                Brush ink = button.IsMouseOver || button.IsKeyboardFocused ? chrome.SelectionText : chrome.Text;
                label.Foreground = ink;
                LauncherChrome.SetIconInk(icon, ink);
            }
            button.MouseEnter += (_, _) => Refresh(); button.MouseLeave += (_, _) => Refresh();
            button.GotKeyboardFocus += (_, _) => Refresh(); button.LostKeyboardFocus += (_, _) => Refresh();
            configure(button, settingsAction);
            settings = button;
        }
        Canvas.SetLeft(settings, (metrics.Diameter - settings.Width) / 2);
        Canvas.SetTop(settings, metrics.SettingsTop); canvas.Children.Add(settings);
        return canvas;
    }

    private static void AddShape(Canvas canvas, LauncherAction action, Geometry geometry, Point labelCenter,
        bool primary, RadialMetrics metrics, LauncherChrome chrome, Action<Button, LauncherAction>? configure)
    {
        var bounds = geometry.Bounds;
        geometry.Transform = new TranslateTransform(-bounds.X + 1, -bounds.Y + 1);
        if (geometry.CanFreeze) geometry.Freeze();
        var face = new Canvas { Width = bounds.Width + 2, Height = bounds.Height + 2 };
        Brush baseFill = primary ? chrome.Capture : chrome.Raised;
        Brush ink = primary ? chrome.SelectionText : chrome.Text;
        var path = new System.Windows.Shapes.Path { Data = geometry, Fill = baseFill, Stroke = chrome.Edge, StrokeThickness = 1, Stretch = Stretch.None };
        face.Children.Add(path);
        var label = new StackPanel { Width = primary ? 70 : metrics.OuterLabelWidth, IsHitTestVisible = false };
        Brush iconInk = !primary && action.Id == CommandIds.RecordScreen ? chrome.Danger : ink;
        var icon = chrome.Icon(action.Glyph, primary ? 22 : 20, iconInk); icon.Tag = "keep";
        label.Children.Add(icon);
        var text = new TextBlock
        {
            Text = action.Label, Foreground = ink, Tag = "keep", TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 3, 0, 0), FontSize = 12, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, LineHeight = 14, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        label.Children.Add(text);
        Canvas.SetLeft(label, labelCenter.X - bounds.X + 1 - label.Width / 2);
        Canvas.SetTop(label, labelCenter.Y - bounds.Y + 1 - 24);
        face.Children.Add(label);

        FrameworkElement element = face;
        if (configure is not null)
        {
            var button = new Button
            {
                Template = LauncherChrome.ContentButtonTemplate(), Content = face, Width = face.Width,
                Height = face.Height, Padding = new Thickness(0), FocusVisualStyle = null, Cursor = Cursors.Hand,
            };
            void Refresh()
            {
                bool active = button.IsMouseOver || button.IsKeyboardFocused;
                path.Fill = active ? chrome.Selection : baseFill;
                path.Stroke = active ? chrome.SelectionText : chrome.Edge;
                path.StrokeThickness = active ? 2 : 1;
                text.Foreground = active ? chrome.SelectionText : ink;
                LauncherChrome.SetIconInk(icon, active ? chrome.SelectionText : iconInk);
            }
            button.MouseEnter += (_, _) => Refresh(); button.MouseLeave += (_, _) => Refresh();
            button.GotKeyboardFocus += (_, _) => Refresh(); button.LostKeyboardFocus += (_, _) => Refresh();
            configure(button, action);
            element = button;
        }
        Canvas.SetLeft(element, bounds.X - 1); Canvas.SetTop(element, bounds.Y - 1);
        canvas.Children.Add(element);
    }

    private static Point At(Point center, double degrees, double radius)
    {
        double radians = degrees * Math.PI / 180;
        return new(center.X + Math.Cos(radians) * radius, center.Y + Math.Sin(radians) * radius);
    }

    private static Geometry Sector(Point center, RadialMetrics metrics, double start, double end)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(At(center, start, metrics.Outer), isFilled: true, isClosed: true);
            ctx.ArcTo(At(center, end, metrics.Outer), new Size(metrics.Outer, metrics.Outer), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(At(center, end, metrics.Inner), true, false);
            ctx.ArcTo(At(center, start, metrics.Inner), new Size(metrics.Inner, metrics.Inner), 0, false, SweepDirection.Counterclockwise, true, false);
            ctx.LineTo(At(center, start, metrics.Outer), true, false);
        }
        return geometry;
    }
}
