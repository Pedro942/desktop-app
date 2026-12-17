# Draws the Casiers icon (original artwork) and writes assets\app.ico.
param([string]$Out = (Join-Path (Split-Path $PSScriptRoot -Parent) 'assets\app.ico'))

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class CasiersIcon
{
    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        float d = rad * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Bitmap Draw(int s)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float m = s * 0.04f;
            var r = new RectangleF(m, m, s - 2 * m, s - 2 * m);
            using (var path = Rounded(r, s * 0.22f))
            using (var br = new LinearGradientBrush(r, Color.FromArgb(255, 70, 120, 255), Color.FromArgb(255, 146, 84, 248), 45f))
                g.FillPath(br, path);

            float pad = s * 0.21f, gap = s * 0.085f, t = (s - 2 * pad - gap) / 2f;
            for (int i = 0; i < 2; i++)
            for (int j = 0; j < 2; j++)
            {
                var tr = new RectangleF(pad + i * (t + gap), pad + j * (t + gap), t, t);
                int a = (i == 1 && j == 0) ? 140 : 245;
                using (var tp = Rounded(tr, t * 0.26f))
                using (var b = new SolidBrush(Color.FromArgb(a, 255, 255, 255)))
                    g.FillPath(b, tp);
            }
        }
        return bmp;
    }

    static byte[] Dib(Bitmap bmp)
    {
        int s = bmp.Width;
        int maskStride = ((s + 31) / 32) * 4;
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
            w.Write(0); w.Write(s * s * 4 + maskStride * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = s - 1; y >= 0; y--)
                for (int x = 0; x < s; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
                }
            w.Write(new byte[maskStride * s]);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static void Write(string file)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var blobs = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (var bmp = Draw(s))
            {
                if (s >= 256)
                {
                    using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); blobs.Add(ms.ToArray()); }
                }
                else blobs.Add(Dib(bmp));
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        using (var fs = File.Create(file))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(blobs[i].Length); w.Write(offset);
                offset += blobs[i].Length;
            }
            foreach (var b in blobs) w.Write(b);
        }
    }
}
"@

[CasiersIcon]::Write($Out)
"icon written: $Out"
