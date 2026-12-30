using System.Buffers;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ZZZScannerNext.Scanning;

// Search only the dark heading strip above the first row. These boxes propose
// an OCR crop, never a decision that the warehouse is open or a count is valid.
internal static class WarehouseHeaderLocator
{
    internal static Rectangle Band(Rectangle client)
    {
        int X(int x) => client.X + (int)Math.Round(x * client.Width / 1920d);
        int Y(int y) => client.Y + (int)Math.Round(y * client.Height / 1080d);
        return Rectangle.FromLTRB(X(16), Y(113), X(660), Y(200));
    }

    internal static Rectangle Locate(Bitmap frame, Rectangle band)
    {
        if (band.Width < 32 || band.Height < 8 || !new Rectangle(Point.Empty, frame.Size).Contains(band))
            return Rectangle.Empty;

        var scale = band.Width / 644d;
        // A one-pixel zero border lets the flood fill visit all eight neighbours.
        int stride = band.Width + 2, length = checked(stride * (band.Height + 2));
        var mask = ArrayPool<byte>.Shared.Rent(length);
        var queue = ArrayPool<int>.Shared.Rent(length);
        try
        {
            Array.Clear(mask, 0, length);
            Threshold(frame, band, mask, stride);
            var glyphs = new List<Rectangle>();
            for (int i = stride; i < length - stride; i++)
            {
                if (mask[i] == 0) continue;
                var box = Component(mask, stride, queue, i, out int area);
                if (box.Height >= 7 * scale && box.Height <= 35 * scale &&
                    box.Width <= 95 * scale && area >= 9 * scale * scale)
                    glyphs.Add(box);
            }
            return FitLine(glyphs, band, scale);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(mask);
            ArrayPool<int>.Shared.Return(queue);
        }
    }

    private static void Threshold(Bitmap frame, Rectangle band, byte[] mask, int stride)
    {
        var pixels = frame.LockBits(band, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[band.Width * 3];
            for (int y = 0; y < band.Height; y++)
            {
                Marshal.Copy(IntPtr.Add(pixels.Scan0, y * pixels.Stride), row, 0, row.Length);
                for (int x = 0, p = 0; x < band.Width; x++, p += 3)
                {
                    if (29 * row[p] + 150 * row[p + 1] + 77 * row[p + 2] > 88 * 256)
                        mask[(y + 1) * stride + x + 1] = 1;
                }
            }
        }
        finally { frame.UnlockBits(pixels); }
    }

    private static Rectangle Component(byte[] mask, int stride, int[] queue, int start, out int area)
    {
        queue[0] = start;
        mask[start] = 0;
        int count = 1, l = stride, t = int.MaxValue, r = 0, b = 0;
        for (int head = 0; head < count; head++)
        {
            int index = queue[head], x = index % stride - 1, y = index / stride - 1;
            l = Math.Min(l, x); r = Math.Max(r, x);
            t = Math.Min(t, y); b = Math.Max(b, y);
            for (int row = index - stride; row <= index + stride; row += stride)
            for (int next = row - 1; next <= row + 1; next++)
            {
                if (mask[next] == 0) continue;
                mask[next] = 0;
                queue[count++] = next;
            }
        }
        area = count;
        return Rectangle.FromLTRB(l, t, r + 1, b + 1);
    }

    private static Rectangle FitLine(List<Rectangle> glyphs, Rectangle band, double scale)
    {
        if (glyphs.Count is < 5 or > 128) return Rectangle.Empty;
        static double Mid(Rectangle r) => r.Top + r.Height * .5;
        var center = Mid(glyphs.MaxBy(a => glyphs.Count(b => Math.Abs(Mid(a) - Mid(b)) < 10 * scale)));
        var bounds = Rectangle.Empty;
        int letters = 0;
        foreach (var glyph in glyphs.Where(b => Math.Abs(center - Mid(b)) < 10 * scale).OrderBy(b => b.Left))
        {
            if (letters > 0 && glyph.Left - bounds.Right > 42 * scale) break;
            bounds = letters++ == 0 ? glyph : Rectangle.Union(bounds, glyph);
        }
        if (letters < 5 || bounds.Left > 96 * scale || bounds.Width < 135 * scale) return Rectangle.Empty;
        int pad = (int)Math.Round(8 * scale), half = (int)Math.Round(20 * scale);
        int midY = band.Y + (int)Math.Round(Mid(bounds));
        return Rectangle.Intersect(band, Rectangle.FromLTRB(
            band.Left + bounds.Left - pad, midY - half, band.Left + bounds.Right + pad, midY + half));
    }
}
