// Crops the icon's rounded tile out of its artwork and scales it to icon
// sizes. Used by make-icon.ps1 (compiled there with Add-Type, so plain C# 5).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class IconCutter
{
    /// The tile alone on a transparent square. The artwork is already
    /// transparent around the tile; its soft drop shadow, which suits a
    /// Mac Dock but not a Windows taskbar, is left out.
    public static Bitmap Cut(string path, out string report)
    {
        using (var source = new Bitmap(path))
        {
            int w = source.Width, h = source.Height;
            var px = Read(source);

            // The tile is where the artwork is nearly opaque.
            int left = w, right = -1, top = h, bottom = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (px[(y * w + x) * 4 + 3] > 230)
                    {
                        if (x < left) left = x;
                        if (x > right) right = x;
                        if (y < top) top = y;
                        if (y > bottom) bottom = y;
                    }

            // A square around it, with the tile's own soft edge but not the
            // shadow beyond it.
            int pad = 2;
            int side = Math.Max(right - left, bottom - top) + 1 + pad * 2;
            int ox = (left + right + 1) / 2 - side / 2, oy = (top + bottom + 1) / 2 - side / 2;
            var output = new byte[side * side * 4];
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    int sx = ox + x, sy = oy + y;
                    if (sx < left - pad || sx > right + pad || sy < top - pad || sy > bottom + pad) continue;
                    if (sx < 0 || sy < 0 || sx >= w || sy >= h) continue;
                    int i = (sy * w + sx) * 4, o = (y * side + x) * 4;
                    double alpha = px[i + 3] / 255.0;
                    // Premultiplied, so what is fully transparent carries no colour.
                    output[o] = (byte)(px[i] * alpha);
                    output[o + 1] = (byte)(px[i + 1] * alpha);
                    output[o + 2] = (byte)(px[i + 2] * alpha);
                    output[o + 3] = px[i + 3];
                }
            }
            var cut = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
            Write(cut, output);
            report = string.Format("tile {0},{1} to {2},{3}; cut to {4} px", left, top, right, bottom, side);
            return cut;
        }
    }

    /// The tile at an icon size, leaving a small margin all round.
    public static Bitmap Scale(Bitmap tile, int size, double margin)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            var inner = (int)Math.Round(size * (1 - 2 * margin));
            var at = (size - inner) / 2;
            using (var attributes = new ImageAttributes())
            {
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(tile, new Rectangle(at, at, inner, inner), 0, 0, tile.Width, tile.Height, GraphicsUnit.Pixel, attributes);
            }
        }
        return bmp;
    }

    private static byte[] Read(Bitmap b)
    {
        var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[b.Width * b.Height * 4];
        for (int y = 0; y < b.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * b.Width * 4, b.Width * 4);
        b.UnlockBits(data);
        return bytes;
    }

    private static void Write(Bitmap b, byte[] bytes)
    {
        var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (int y = 0; y < b.Height; y++) Marshal.Copy(bytes, y * b.Width * 4, data.Scan0 + y * data.Stride, b.Width * 4);
        b.UnlockBits(data);
    }
}
