using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using LedColor = Windows.UI.Color;

namespace DesktopApp
{
    // One small downsample, then five columns by three rows shared by every device.
    // Only the smoothed colours leave this object. Frames are never saved.
    internal sealed class ScreenPalette : IDisposable
    {
        internal const int W = 80, H = 45;
        readonly Bitmap small = new Bitmap(W, H, PixelFormat.Format32bppRgb);
        readonly byte[] pixels = new byte[W * H * 4];
        readonly double[,] sums = new double[15, 4];
        readonly double[,] rgb = new double[15, 3];
        bool first = true;

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr target, int x, int y, int w, int h,
            IntPtr source, int sx, int sy, int sw, int sh, uint rop);

        public bool Sample(Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return false;
            using (var graphics = Graphics.FromImage(small))
            {
                IntPtr src = GetDC(IntPtr.Zero);
                if (src == IntPtr.Zero) return false;
                try
                {
                    IntPtr dst = graphics.GetHdc();
                    try
                    {
                        SetStretchBltMode(dst, 3); // COLORONCOLOR, sparse sampling
                        if (!StretchBlt(dst, 0, 0, W, H, src, bounds.X, bounds.Y,
                            bounds.Width, bounds.Height, 0x00CC0020)) return false;
                    }
                    finally { graphics.ReleaseHdc(dst); }
                }
                finally { ReleaseDC(IntPtr.Zero, src); }
            }
            var data = small.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
            finally { small.UnlockBits(data); }
            Update(pixels);
            return true;
        }

        internal void Update(byte[] bgra)
        {
            Array.Clear(sums, 0, sums.Length);
            for (int y = 0, k = 0; y < H; y++)
            for (int x = 0; x < W; x++, k += 4)
            {
                int r = bgra[k+2], g = bgra[k+1], b = bgra[k];
                int high = Math.Max(r, Math.Max(g, b)), low = Math.Min(r, Math.Min(g, b));
                // Keep black bars and white captions from washing out coloured scenes.
                double weight = high < 12 ? 0.06 : 0.32 + (high - low) / 46.0;
                int zone = (y / (H / 3)) * 5 + x / (W / 5);
                sums[zone,0] += r * weight;
                sums[zone,1] += g * weight;
                sums[zone,2] += b * weight;
                sums[zone,3] += weight;
            }
            for (int z = 0; z < 15; z++)
            {
                double floor = Math.Min(sums[z,0], Math.Min(sums[z,1], sums[z,2]));
                for (int c = 0; c < 3; c++)
                {
                    double v = (sums[z,c] + 0.30 * (sums[z,c] - floor)) / sums[z,3];
                    rgb[z,c] += (Math.Min(255, v) - rgb[z,c]) * (first ? 1 : 0.38);
                }
            }
            first = false;
        }

        // Coordinates in [0,1]. Negative x or y averages along that axis.
        internal LedColor At(double x, double y)
        {
            double r = 0, g = 0, b = 0, total = 0;
            for (int i = 0; i < 15; i++)
            {
                double wx = x < 0 ? 1 : Math.Max(0, 1 - Math.Abs(i % 5 - 4*x));
                double wy = y < 0 ? 1 : Math.Max(0, 1 - Math.Abs(i / 5 - 2*y));
                double w = wx * wy;
                r += w * rgb[i,0]; g += w * rgb[i,1]; b += w * rgb[i,2]; total += w;
            }
            return LedColor.FromArgb(255, (byte)Math.Round(r / total), (byte)Math.Round(g / total), (byte)Math.Round(b / total));
        }

        public void Dispose() { small.Dispose(); Array.Clear(pixels, 0, pixels.Length); }
    }
}
