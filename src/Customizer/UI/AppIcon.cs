using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using Customizer.Native;

namespace Customizer.UI;

/// <summary>Draws the program icon (a crosshair over a text caret) so no image files are needed at runtime.</summary>
static class AppIcon
{
    public static Bitmap Draw(int size, bool enabled = true)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;
        var main = enabled ? Color.FromArgb(37, 99, 235) : Color.FromArgb(140, 140, 140);
        using (var b = new SolidBrush(main))
            g.FillEllipse(b, 1 * s, 1 * s, 30 * s, 30 * s);
        using var pen = new Pen(Color.White, Math.Max(1.5f, 2.6f * s));
        g.DrawEllipse(pen, 9 * s, 9 * s, 14 * s, 14 * s);
        g.DrawLine(pen, 16 * s, 4 * s, 16 * s, 10 * s);
        g.DrawLine(pen, 16 * s, 22 * s, 16 * s, 28 * s);
        g.DrawLine(pen, 4 * s, 16 * s, 10 * s, 16 * s);
        g.DrawLine(pen, 22 * s, 16 * s, 28 * s, 16 * s);
        using (var dot = new SolidBrush(enabled ? Color.FromArgb(250, 204, 21) : Color.White))
            g.FillEllipse(dot, 13.5f * s, 13.5f * s, 5 * s, 5 * s);
        return bmp;
    }

    public static Icon Create(int size, bool enabled = true)
    {
        using var bmp = Draw(size, enabled);
        var h = bmp.GetHicon();
        using var tmp = Icon.FromHandle(h);
        var icon = (Icon)tmp.Clone();
        Win32.DestroyIcon(h);
        return icon;
    }
}
