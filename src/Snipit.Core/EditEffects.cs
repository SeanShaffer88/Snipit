namespace Snipit.Core;

/// <summary>
/// Privacy effects baked into a BGRA pixel buffer (4 bytes per pixel) over a region.
/// Pure pixel math so it is headlessly testable; the editor calls these on its base
/// image and keeps the previous buffer on the undo stack.
/// </summary>
public static class EditEffects
{
    /// <summary>Covers the region with block-averaged pixels (mosaic). Block size is clamped to 2..64.</summary>
    public static void Pixelate(byte[] bgra, int width, int height, RectPx region, int block)
    {
        block = Math.Clamp(block, 2, 64);
        var r = Clamp(region, width, height);
        if (r.IsEmpty) return;
        for (int by = r.Y; by < r.Y + r.Height; by += block)
        {
            int bh = Math.Min(block, r.Y + r.Height - by);
            for (int bx = r.X; bx < r.X + r.Width; bx += block)
            {
                int bw = Math.Min(block, r.X + r.Width - bx);
                Average(bgra, width, bx, by, bw, bh, out byte b2, out byte g2, out byte r2, out byte a2);
                for (int y = by; y < by + bh; y++)
                {
                    int row = y * width * 4;
                    for (int x = bx; x < bx + bw; x++)
                    {
                        int i = row + x * 4;
                        bgra[i] = b2; bgra[i + 1] = g2; bgra[i + 2] = r2; bgra[i + 3] = a2;
                    }
                }
            }
        }
    }

    /// <summary>Box-blurs the region in place (horizontal then vertical pass). Radius is clamped to 1..64.</summary>
    public static void Blur(byte[] bgra, int width, int height, RectPx region, int radius)
    {
        radius = Math.Clamp(radius, 1, 64);
        var r = Clamp(region, width, height);
        if (r.IsEmpty) return;
        int stride = width * 4;
        var work = new byte[r.Width * r.Height * 4];
        for (int y = 0; y < r.Height; y++)
            Array.Copy(bgra, (r.Y + y) * stride + r.X * 4, work, y * r.Width * 4, r.Width * 4);
        var pass = new byte[work.Length];
        BoxPass(work, pass, r.Width, r.Height, radius, horizontal: true);
        BoxPass(pass, work, r.Width, r.Height, radius, horizontal: false);
        for (int y = 0; y < r.Height; y++)
            Array.Copy(work, y * r.Width * 4, bgra, (r.Y + y) * stride + r.X * 4, r.Width * 4);
    }

    private static void BoxPass(byte[] src, byte[] dst, int w, int h, int radius, bool horizontal)
    {
        int outer = horizontal ? h : w, inner = horizontal ? w : h;
        int innerStep = horizontal ? 4 : w * 4, outerStep = horizontal ? w * 4 : 4;
        for (int o = 0; o < outer; o++)
        {
            for (int i = 0; i < inner; i++)
            {
                int sumB = 0, sumG = 0, sumR = 0, sumA = 0, n = 0;
                for (int k = i - radius; k <= i + radius; k++)
                {
                    int kk = Math.Clamp(k, 0, inner - 1);
                    int idx = o * outerStep + kk * innerStep;
                    sumB += src[idx]; sumG += src[idx + 1]; sumR += src[idx + 2]; sumA += src[idx + 3]; n++;
                }
                int di = o * outerStep + i * innerStep;
                dst[di] = (byte)(sumB / n); dst[di + 1] = (byte)(sumG / n); dst[di + 2] = (byte)(sumR / n); dst[di + 3] = (byte)(sumA / n);
            }
        }
    }

    private static void Average(byte[] bgra, int width, int x, int y, int w, int h, out byte b2, out byte g2, out byte r2, out byte a2)
    {
        long sb = 0, sg = 0, sr = 0, sa = 0;
        for (int yy = y; yy < y + h; yy++)
        {
            int row = yy * width * 4;
            for (int xx = x; xx < x + w; xx++)
            {
                int i = row + xx * 4;
                sb += bgra[i]; sg += bgra[i + 1]; sr += bgra[i + 2]; sa += bgra[i + 3];
            }
        }
        long n = (long)w * h;
        b2 = (byte)(sb / n); g2 = (byte)(sg / n); r2 = (byte)(sr / n); a2 = (byte)(sa / n);
    }

    private static RectPx Clamp(RectPx region, int width, int height)
    {
        var r = region.Intersect(new RectPx(0, 0, width, height));
        return r.IsEmpty ? RectPx.Empty : r;
    }
}
