
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;

class FalconIcon
{
    static GraphicsPath Ell(RectangleF r) { var p = new GraphicsPath(); p.AddEllipse(r); return p; }

    static Bitmap Draw(int S)
    {
        var bmp = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);
            g.ScaleTransform(S / 256f, S / 256f);

            // backdrop: rounded square with blue gradient
            var bg = new RectangleF(8, 8, 240, 240);
            using (var bp = new GraphicsPath())
            {
                float r = 56;
                bp.AddArc(bg.X, bg.Y, r, r, 180, 90);
                bp.AddArc(bg.Right - r, bg.Y, r, r, 270, 90);
                bp.AddArc(bg.Right - r, bg.Bottom - r, r, r, 0, 90);
                bp.AddArc(bg.X, bg.Bottom - r, r, r, 90, 90);
                bp.CloseFigure();
                using (var br = new LinearGradientBrush(bg, Color.FromArgb(255, 62, 132, 240), Color.FromArgb(255, 22, 46, 110), 90f))
                    g.FillPath(br, bp);
            }

            // body
            using (var br = new SolidBrush(Color.FromArgb(255, 120, 74, 40)))
                g.FillEllipse(br, 60, 150, 136, 100);
            // belly
            using (var br = new SolidBrush(Color.FromArgb(255, 246, 232, 205)))
                g.FillEllipse(br, 84, 166, 88, 74);

            // wings
            var leftWing = new PointF[] { new PointF(70, 168), new PointF(24, 196), new PointF(46, 232), new PointF(92, 214) };
            var rightWing = new PointF[] { new PointF(186, 168), new PointF(232, 196), new PointF(210, 232), new PointF(164, 214) };
            using (var br = new SolidBrush(Color.FromArgb(255, 96, 58, 30)))
            {
                g.FillPolygon(br, leftWing);
                g.FillPolygon(br, rightWing);
            }

            // head
            using (var br = new SolidBrush(Color.FromArgb(255, 132, 82, 46)))
                g.FillEllipse(br, 46, 28, 164, 150);

            // dark mask band
            using (var br = new SolidBrush(Color.FromArgb(255, 58, 36, 20)))
                g.FillEllipse(br, 58, 68, 140, 62);

            // white face patch (lower)
            using (var br = new SolidBrush(Color.FromArgb(255, 250, 243, 226)))
                g.FillEllipse(br, 72, 84, 112, 88);

            // eyes
            using (var white = new SolidBrush(Color.White))
            using (var dark = new SolidBrush(Color.FromArgb(255, 24, 24, 28)))
            {
                g.FillEllipse(white, 86, 86, 34, 34);
                g.FillEllipse(white, 136, 86, 34, 34);
                g.FillEllipse(dark, 97, 97, 16, 16);
                g.FillEllipse(dark, 147, 97, 16, 16);
            }
            using (var hi = new SolidBrush(Color.White))
            {
                g.FillEllipse(hi, 101, 99, 6, 6);
                g.FillEllipse(hi, 151, 99, 6, 6);
            }

            // beak (yellow, rounded triangle)
            using (var br = new SolidBrush(Color.FromArgb(255, 245, 179, 1)))
            {
                var beak = new GraphicsPath();
                beak.AddPolygon(new PointF[] { new PointF(112, 128), new PointF(144, 128), new PointF(128, 162) });
                g.FillPath(br, beak);
            }
            using (var pen = new Pen(Color.FromArgb(255, 190, 130, 0), 3f))
                g.DrawLine(pen, 116, 134, 140, 134);

            // cheek marks (falcon mustache)
            using (var br = new SolidBrush(Color.FromArgb(255, 58, 36, 20)))
            {
                var l = new GraphicsPath(); l.AddPolygon(new PointF[] { new PointF(74, 118), new PointF(94, 128), new PointF(78, 138) }); g.FillPath(br, l);
                var r2 = new GraphicsPath(); r2.AddPolygon(new PointF[] { new PointF(182, 118), new PointF(162, 128), new PointF(178, 138) }); g.FillPath(br, r2);
            }

            // feet
            using (var br = new SolidBrush(Color.FromArgb(255, 245, 179, 1)))
            {
                g.FillEllipse(br, 96, 226, 26, 14);
                g.FillEllipse(br, 134, 226, 26, 14);
            }
        }
        return bmp;
    }

    // 32 位 DIB 条目：.NET 的 Icon 类只认 BMP 格式的小图标条目，PNG 条目会解出噪点
    static byte[] DibBytes(int S)
    {
        using (var b = Draw(S))
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(40);                 // biSize
            w.Write(S);                  // biWidth
            w.Write(S * 2);              // biHeight = XOR + AND 两张
            w.Write((ushort)1);          // biPlanes
            w.Write((ushort)32);         // biBitCount
            w.Write(0); w.Write(S * S * 4);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = S - 1; y >= 0; y--)
            {
                for (int x = 0; x < S; x++)
                {
                    Color c = b.GetPixel(x, y);
                    w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
                }
            }
            int maskRow = ((S + 31) / 32) * 4;   // AND 掩码整行按 4 字节对齐
            byte[] zero = new byte[maskRow];
            for (int y = 0; y < S; y++) { w.Write(zero); }
            w.Flush();
            return ms.ToArray();
        }
    }

    static void WriteIco(string path, int[] sizes)
    {
        var imgs = new List<byte[]>();
        foreach (var s in sizes)
        {
            if (s >= 256)
            {
                using (var b = Draw(s))
                using (var ms = new MemoryStream())
                {
                    b.Save(ms, ImageFormat.Png);
                    imgs.Add(ms.ToArray());
                }
            }
            else
            {
                imgs.Add(DibBytes(s));
            }
        }
        using (var fs = new FileStream(path, FileMode.Create))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((ushort)1); w.Write((ushort)32);
                w.Write(imgs[i].Length);
                w.Write(offset);
                offset += imgs[i].Length;
            }
            foreach (var d in imgs) w.Write(d);
        }
    }

    static void Main(string[] args)
    {
        string dir = args[0];
        using (var b = Draw(256)) b.Save(Path.Combine(dir, "falcon_preview.png"), ImageFormat.Png);
        WriteIco(Path.Combine(dir, "falcon.ico"), new int[] { 16, 24, 32, 48, 64, 128, 256 });
        using (var b = Draw(48)) b.Save(Path.Combine(dir, "falcon_48.png"), ImageFormat.Png);
        Console.WriteLine("ok");
    }
}
