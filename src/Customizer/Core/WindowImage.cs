using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Customizer.Native;

namespace Customizer.Core;

/// <summary>A snapshot of a top-level window's pixels. Coordinates are relative to the window rectangle.</summary>
public sealed class WindowImage : IDisposable
{
    public Bitmap Bitmap { get; }
    public int Width { get; }
    public int Height { get; }
    readonly int[] px;
    public Rectangle WindowRect { get; }

    WindowImage(Bitmap bmp, Rectangle windowRect)
    {
        Bitmap = bmp;
        Width = bmp.Width;
        Height = bmp.Height;
        WindowRect = windowRect;
        px = new int[Width * Height];
        var data = bmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, px, y * Width, Width);
        }
        finally { bmp.UnlockBits(data); }
    }

    public Color this[int x, int y] => Color.FromArgb(px[y * Width + x] | unchecked((int)0xFF000000));

    /// <summary>Captures the window with PrintWindow (works even when it is partly covered); falls back to a screen grab.</summary>
    public static WindowImage? Capture(IntPtr hwnd)
    {
        var r = Win.Rect(hwnd);
        if (r.Width <= 0 || r.Height <= 0 || r.Width > 16000 || r.Height > 16000) return null;
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        bool ok;
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            ok = Win32.PrintWindow(hwnd, hdc, Win32.PW_RENDERFULLCONTENT);
            g.ReleaseHdc(hdc);
        }
        var img = new WindowImage(bmp, r);
        if (!ok || img.LooksBlank())
        {
            img.Dispose();
            bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
                g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            img = new WindowImage(bmp, r);
        }
        return img;
    }

    bool LooksBlank()
    {
        int step = Math.Max(1, px.Length / 4000);
        int first = px[0] & 0xFFFFFF;
        for (int i = 0; i < px.Length; i += step)
            if ((px[i] & 0xFFFFFF) != first) return false;
        return true;
    }

    /// <summary>A cheap fingerprint used to skip OCR when nothing changed.</summary>
    public long Fingerprint()
    {
        long h = 1469598103934665603L;
        int step = Math.Max(1, px.Length / 20000);
        for (int i = 0; i < px.Length; i += step) h = (h ^ px[i]) * 1099511628211L;
        return h ^ Width * 31 ^ Height;
    }

    static int Dist(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    /// <summary>Most common colour along the edge of the rectangle: usually the background behind the text.</summary>
    public Color BorderColor(Rectangle r)
    {
        r.Intersect(new Rectangle(0, 0, Width, Height));
        if (r.Width <= 0 || r.Height <= 0) return Color.White;
        var buckets = new Dictionary<int, (int n, long r, long g, long b)>();
        void Add(int x, int y)
        {
            var c = this[x, y];
            int key = (c.R >> 4) << 8 | (c.G >> 4) << 4 | (c.B >> 4);
            buckets.TryGetValue(key, out var v);
            buckets[key] = (v.n + 1, v.r + c.R, v.g + c.G, v.b + c.B);
        }
        for (int x = r.Left; x < r.Right; x++) { Add(x, r.Top); Add(x, r.Bottom - 1); }
        for (int y = r.Top; y < r.Bottom; y++) { Add(r.Left, y); Add(r.Right - 1, y); }
        var best = (n: 0, r: 0L, g: 0L, b: 0L);
        foreach (var v in buckets.Values) if (v.n > best.n) best = v;
        return Color.FromArgb((int)(best.r / best.n), (int)(best.g / best.n), (int)(best.b / best.n));
    }

    /// <summary>Finds the bounding box of "ink" (pixels clearly different from the background) and the ink colour.</summary>
    public (Rectangle box, Color color, bool found) Ink(Rectangle r, Color bg)
    {
        r.Intersect(new Rectangle(0, 0, Width, Height));
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, maxD = 0;
        for (int y = r.Top; y < r.Bottom; y++)
            for (int x = r.Left; x < r.Right; x++)
            {
                int d = Dist(this[x, y], bg);
                if (d > maxD) maxD = d;
            }
        if (maxD < 60) return (r, bg.GetBrightness() > 0.5 ? Color.Black : Color.White, false);
        int threshold = Math.Max(60, maxD / 2);
        // Rows/columns that are almost entirely "ink" are borders or separator lines, not text: skip them.
        var rowInk = new int[r.Height];
        var colInk = new int[r.Width];
        for (int y = r.Top; y < r.Bottom; y++)
            for (int x = r.Left; x < r.Right; x++)
                if (Dist(this[x, y], bg) >= threshold) { rowInk[y - r.Top]++; colInk[x - r.Left]++; }
        long sr = 0, sg = 0, sb = 0; int n = 0;
        for (int y = r.Top; y < r.Bottom; y++)
            for (int x = r.Left; x < r.Right; x++)
            {
                // Only near the edges: a tall letter stem in a tight box must not be mistaken for a border.
                bool nearEdgeRow = y - r.Top < 5 || r.Bottom - 1 - y < 5;
                bool nearEdgeCol = x - r.Left < 5 || r.Right - 1 - x < 5;
                if (nearEdgeRow && r.Width > 8 && rowInk[y - r.Top] > r.Width * 0.6) continue;
                if (nearEdgeCol && r.Height > 8 && colInk[x - r.Left] > r.Height * 0.6) continue;
                // Corners: the curve of a rounded border pokes in here; text never sits only there.
                if (r.Width > 30 && r.Height > 16 && (y - r.Top < 4 || r.Bottom - 1 - y < 4) && (x - r.Left < 7 || r.Right - 1 - x < 7)) continue;
                var c = this[x, y];
                int d = Dist(c, bg);
                if (d < threshold) continue;
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (d >= maxD * 3 / 4) { sr += c.R; sg += c.G; sb += c.B; n++; }
            }
        if (maxX < 0) return (r, bg.GetBrightness() > 0.5 ? Color.Black : Color.White, false);
        var color = n > 0 ? Color.FromArgb((int)(sr / n), (int)(sg / n), (int)(sb / n)) : Color.Black;
        return (Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1), color, true);
    }

    public void Dispose() => Bitmap.Dispose();
}
