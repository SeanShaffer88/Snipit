using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

internal readonly record struct WatermarkOptions(string Text, bool Tiled, Color Color, int Opacity);

/// <summary>One bounded glyph layout, used by both the preview and the source-resolution alpha mask.</summary>
internal sealed class TextWatermark
{
    internal const int MaxCharacters = 64;
    private const int MaxTilesPerAxis = 12;
    private readonly Geometry _ink;
    private readonly Rect _inkBounds;
    private readonly double _scale, _padding;
    private readonly int _width, _height;
    private readonly bool _tiled;

    private TextWatermark(Geometry ink, Rect inkBounds, double scale, double padding, int width, int height, bool tiled)
    {
        _ink = ink;
        _inkBounds = inkBounds;
        _scale = scale;
        _padding = padding;
        _width = width;
        _height = height;
        _tiled = tiled;
    }

    internal static TextWatermark? Create(int width, int height, WatermarkOptions options)
    {
        if (!WatermarkBlend.Supports(width, height) || options.Opacity is < 10 or > 90) return null;
        string text = options.Text.Trim();
        if (text.Length is 0 or > MaxCharacters || text.Any(char.IsControl)) return null;
        double size = Math.Clamp(width / 36d, 14, 72);
        var textLayout = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, Brushes.White, 1.0);
        var ink = textLayout.BuildGeometry(new Point());
        Rect bounds = ink.Bounds;
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return null;
        ink.Freeze();

        double padding = Math.Clamp(Math.Min(width, height) / 20d, 2, 18);
        double projectedWidth = bounds.Width, projectedHeight = bounds.Height;
        if (options.Tiled)
        {
            // Get the rotated bounding size before fitting. Even a thin image can fit a stamp.
            var projected = new RotateTransform(-30).TransformBounds(new Rect(0, 0, bounds.Width, bounds.Height));
            projectedWidth = projected.Width;
            projectedHeight = projected.Height;
        }
        double scale = Math.Min(1, Math.Min((width - padding * 2) / projectedWidth, (height - padding * 2) / projectedHeight));
        return new TextWatermark(ink, bounds, scale, padding, width, height, options.Tiled);
    }

    internal BitmapSource Preview(BitmapSource image, WatermarkOptions options)
    {
        double scale = Math.Min(300d / _width, 130d / _height);
        int width = Math.Max(1, (int)Math.Round(_width * scale)), height = Math.Max(1, (int)Math.Round(_height * scale));
        byte opacity = (byte)((255 * options.Opacity + 50) / 100);
        var tint = new SolidColorBrush(Color.FromArgb(opacity, options.Color.R, options.Color.G, options.Color.B));
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(image, new Rect(0, 0, width, height));
            dc.PushTransform(new ScaleTransform((double)width / _width, (double)height / _height));
            Draw(dc, tint);
            dc.Pop();
        }
        return Render(visual, width, height);
    }

    internal byte[] Coverage()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) Draw(dc, Brushes.White);
        var bitmap = Render(visual, _width, _height);
        var coverage = new byte[_width * _height * 4];
        bitmap.CopyPixels(coverage, _width * 4, 0);
        return coverage;
    }

    private static BitmapSource Render(DrawingVisual visual, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private void Draw(DrawingContext dc, Brush brush)
    {
        double inkWidth = _inkBounds.Width * _scale, inkHeight = _inkBounds.Height * _scale;
        if (!_tiled)
        {
            Stamp(_width - _padding - inkWidth / 2, _height - _padding - inkHeight / 2);
            return;
        }
        var tile = new RotateTransform(-30).TransformBounds(new Rect(0, 0, inkWidth, inkHeight));
        int columns = Math.Clamp((int)(_width / (tile.Width + 48)), 1, MaxTilesPerAxis);
        int rows = Math.Clamp((int)(_height / (tile.Height + 40)), 1, MaxTilesPerAxis);
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
                Stamp(_width * (x + 0.5) / columns, _height * (y + 0.5) / rows);

        void Stamp(double centerX, double centerY)
        {
            dc.PushTransform(new TranslateTransform(centerX, centerY));
            if (_tiled) dc.PushTransform(new RotateTransform(-30));
            dc.PushTransform(new ScaleTransform(_scale, _scale));
            dc.PushTransform(new TranslateTransform(-_inkBounds.X - _inkBounds.Width / 2,
                -_inkBounds.Y - _inkBounds.Height / 2));
            dc.DrawGeometry(brush, null, _ink);
            dc.Pop();
            dc.Pop();
            if (_tiled) dc.Pop();
            dc.Pop();
        }
    }
}
