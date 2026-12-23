using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Snipit.Core;
using Snipit.Native;

namespace Snipit;

/// <summary>A real five-sector pointer menu, with one accessible Button per sector.</summary>
internal sealed class RadialCaptureLauncherWindow : Window
{
    private const double Diameter = 326, SurfaceHeight = 374, Outer = 160, Inner = 52;
    private static readonly Point Center = new(Diameter / 2, Diameter / 2);
    private readonly List<Button> _buttons = [];
    private readonly Action<Action> _dispatch;
    private readonly Action<string> _run;

    public RadialCaptureLauncherWindow(MonitorInfo monitor, int x, int y, Action<Action> dispatch, Action<string> run, IReadOnlyList<string>? toolIds = null)
    {
        _dispatch = dispatch;
        _run = run;
        Title = "Snipit radial capture launcher";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = new FontFamily("Segoe UI");
        AutomationProperties.SetName(this, Title);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

        var canvas = new Canvas { Width = Diameter, Height = SurfaceHeight };
        // The ring background gives the narrow segment gaps a dark, finished edge.
        var disc = new Ellipse
        {
            Width = Diameter - 2, Height = Diameter - 2, Fill = LauncherChrome.Surface,
            Stroke = LauncherChrome.Edge, StrokeThickness = 1, IsHitTestVisible = false,
        };
        Canvas.SetLeft(disc, 1); Canvas.SetTop(disc, 1); canvas.Children.Add(disc);

        // Center first in keyboard order. Its default is the advanced toolbox, never a recursive launcher.
        var slots = RadialLayout.Actions(toolIds);
        AddShape(canvas, slots[0], new EllipseGeometry(Center, 43, 43), Center, true);
        for (int n = 0; n < slots.Count - 1; n++)
        {
            double angle = -90 + n * 72;
            AddShape(canvas, slots[n + 1], Sector(angle - 35.6, angle + 35.6), At(angle, 111), false);
        }

        var settings = new Button { Width = 124, Height = 33, Style = LauncherChrome.RoundedButtonStyle() };
        var caption = new StackPanel { Orientation = Orientation.Horizontal };
        caption.Children.Add(LauncherChrome.Icon(LauncherActions.Primary[6].Glyph, 17));
        caption.Children.Add(new TextBlock { Text = "Settings", Margin = new Thickness(7, 0, 0, 0), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = LauncherChrome.Text });
        settings.Content = caption;
        Configure(settings, LauncherActions.Primary[6]);
        Canvas.SetLeft(settings, (Diameter - settings.Width) / 2); Canvas.SetTop(settings, 334);
        canvas.Children.Add(settings);
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = canvas };

        var work = NativeMethods.WorkArea(monitor.Bounds);
        double scale = monitor.Scale > 0 ? monitor.Scale : 1;
        double shrink = Math.Min(1, Math.Min(work.Width / (Diameter * scale), work.Height / (SurfaceHeight * scale)));
        var rect = LauncherPlacement.AtPointer(work, scale, x, y, Diameter * shrink, SurfaceHeight * shrink, Center.Y * shrink);
        LauncherChrome.Place(this, rect, scale);
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible && !IsActive) Close(); });
        PreviewKeyDown += OnKey;
        Loaded += (_, _) => _buttons[0].Focus();
    }

    private void AddShape(Canvas canvas, LauncherAction action, Geometry geometry, Point labelCenter, bool primary)
    {
        var bounds = geometry.Bounds;
        geometry.Transform = new TranslateTransform(-bounds.X + 1, -bounds.Y + 1);
        if (geometry.CanFreeze) geometry.Freeze();
        var face = new Canvas { Width = bounds.Width + 2, Height = bounds.Height + 2 };
        Brush baseFill = primary ? LauncherChrome.Capture : LauncherChrome.Raised;
        Brush ink = primary ? LauncherChrome.SelectionText : LauncherChrome.Text;
        var path = new System.Windows.Shapes.Path
        {
            Data = geometry, Fill = baseFill, Stroke = LauncherChrome.Edge,
            StrokeThickness = 1, Stretch = Stretch.None,
        };
        face.Children.Add(path);
        var label = new StackPanel { Width = primary ? 82 : 102, IsHitTestVisible = false };
        Brush icon = action.Id == CommandIds.RecordScreen && !SystemParameters.HighContrast
            ? LauncherChrome.BrushOf("#FF7D83") : ink;
        label.Children.Add(LauncherChrome.Icon(action.Glyph, primary ? 25 : 21, icon));
        label.Children.Add(new TextBlock
        {
            Text = action.Label, Foreground = ink, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0), FontSize = primary ? 12 : 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
        });
        Canvas.SetLeft(label, labelCenter.X - bounds.X + 1 - label.Width / 2);
        Canvas.SetTop(label, labelCenter.Y - bounds.Y + 1 - (primary ? 24 : 23));
        face.Children.Add(label);
        var button = new Button
        {
            Template = LauncherChrome.ContentButtonTemplate(), Content = face,
            Width = face.Width, Height = face.Height, Padding = new Thickness(0),
            FocusVisualStyle = null, Cursor = Cursors.Hand,
        };
        void Refresh()
        {
            bool active = button.IsMouseOver || button.IsKeyboardFocused;
            path.Fill = active ? LauncherChrome.Selection : baseFill;
            path.Stroke = active ? LauncherChrome.Focus : LauncherChrome.Edge;
            path.StrokeThickness = active ? 2 : 1;
            // Windows High Contrast selection foreground follows the selected fill.
            label.Children.OfType<TextBlock>().Last().Foreground = active ? LauncherChrome.SelectionText : ink;
            if (SystemParameters.HighContrast) LauncherChrome.SetIconInk(label.Children[0], active ? LauncherChrome.SelectionText : ink);
        }
        button.MouseEnter += (_, _) => Refresh(); button.MouseLeave += (_, _) => Refresh();
        button.GotKeyboardFocus += (_, _) => Refresh(); button.LostKeyboardFocus += (_, _) => Refresh();
        Configure(button, action);
        Canvas.SetLeft(button, bounds.X - 1); Canvas.SetTop(button, bounds.Y - 1);
        canvas.Children.Add(button);
    }

    private void Configure(Button button, LauncherAction action)
    {
        button.ToolTip = action.Help;
        AutomationProperties.SetName(button, action.Label);
        AutomationProperties.SetHelpText(button, action.Help);
        KeyboardNavigation.SetTabIndex(button, _buttons.Count);
        _buttons.Add(button);
        button.Click += (_, _) => _dispatch(() => _run(action.Id));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        int delta = e.Key is Key.Left or Key.Up ? -1 : e.Key is Key.Right or Key.Down ? 1 : 0;
        if (delta == 0) return;
        int current = _buttons.FindIndex(b => b.IsKeyboardFocused);
        _buttons[(Math.Max(0, current) + delta + _buttons.Count) % _buttons.Count].Focus();
        e.Handled = true;
    }

    private static Point At(double degrees, double radius)
    {
        double radians = degrees * Math.PI / 180;
        return new(Center.X + Math.Cos(radians) * radius, Center.Y + Math.Sin(radians) * radius);
    }

    private static Geometry Sector(double start, double end)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(At(start, Outer), isFilled: true, isClosed: true);
            ctx.ArcTo(At(end, Outer), new Size(Outer, Outer), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(At(end, Inner), true, false);
            ctx.ArcTo(At(start, Inner), new Size(Inner, Inner), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        return geometry;
    }
}
