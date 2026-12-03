using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Snipit;

/// <summary>
/// A floating always-on-top copy of a capture — pin-to-screen, like a sticky note.
/// Drag to move, mouse wheel to resize, the ✕ chip (or Esc) to unpin. Pure presentation:
/// the pixels are frozen at pin time, it edits nothing, and closing just destroys the
/// window — nothing is saved or mutated.
/// </summary>
internal sealed class PinWindow : Window
{
    public PinWindow(BitmapSource image, string title)
    {
        Title = title;
        double ratio = image.PixelHeight / (double)Math.Max(1, image.PixelWidth);
        Width = Math.Clamp(image.PixelWidth, 120, 640);
        Height = Math.Max(40, Width * ratio);
        MinWidth = 60; MinHeight = 40;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x23, 0x23, 0x26));

        var img = new Image { Source = image, Stretch = Stretch.Uniform, Tag = EditorChrome.Keep };
        var close = new TextBlock
        {
            Text = "\u2715", Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(0, 4, 6, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Cursor = Cursors.Hand, ToolTip = "Unpin (Esc)", Tag = EditorChrome.Keep,
        };
        close.MouseDown += (_, _) => Close();
        var grid = new Grid();
        grid.Children.Add(img);
        grid.Children.Add(close);
        Content = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x43, 0x43, 0x4A)),
            BorderThickness = new Thickness(1), Child = grid, Tag = EditorChrome.Keep,
        };

        MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch (InvalidOperationException) { /* released mid-drag */ } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        MouseWheel += (_, e) =>
        {
            double factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
            Width = Math.Clamp(Width * factor, 60, 3840);
            Height = Math.Max(40, Width * ratio);
            e.Handled = true;
        };
    }
}
