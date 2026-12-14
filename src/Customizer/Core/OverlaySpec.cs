using System;
using System.Drawing;
using System.Windows.Forms;

namespace Customizer.Core;

/// <summary>Describes one patch of replacement text painted over a window.</summary>
public sealed record OverlaySpec(
    string RuleId,
    IntPtr Target,
    Rectangle RelRect,      // relative to the target window's rectangle
    Size WindowSize,        // target window size when computed (if it changes, the layout may have moved)
    string Text,
    Color Back,
    Color Fore,
    string FontName,
    float FontPx,
    bool Centered,
    int TextY)              // top of the text cell inside the overlay, so baselines line up
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string), (float top, float bottom)> metrics = new();

    /// <summary>
    /// Where the visible ink of <paramref name="text"/> starts and ends, measured from the top of the text cell,
    /// per pixel of font size. Lets us size the font and line up baselines with what is on screen.
    /// </summary>
    static (float top, float bottom) InkMetrics(string text, string fontName)
    {
        text = text.Trim();
        if (text.Length == 0) text = "Ag";
        if (text.Length > 40) text = text[..40];
        return metrics.GetOrAdd((text, fontName), key =>
        {
            const int px = 100;
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            using var font = new Font(key.Item2, px, GraphicsUnit.Pixel);
            var size = TextRenderer.MeasureText(key.Item1, font, Size.Empty, flags);
            using var bmp = new Bitmap(Math.Max(1, size.Width + 20), Math.Max(1, size.Height + 20), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                TextRenderer.DrawText(g, key.Item1, font, new Point(10, 10), Color.Black, Color.White, flags);
            }
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var row = new int[bmp.Width];
            int top = -1, bottom = -1;
            for (int y = 0; y < bmp.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, bmp.Width);
                bool ink = false;
                foreach (var v in row) if ((v & 0xFF) < 128) { ink = true; break; }
                if (ink) { if (top < 0) top = y; bottom = y; }
            }
            bmp.UnlockBits(data);
            if (top < 0) return (0.25f, 0.95f);
            return ((top - 10) / (float)px, (bottom + 1 - 10) / (float)px);
        });
    }

    static Color? ParseColor(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        try { return ColorTranslator.FromHtml(s.Trim()); } catch { return null; }
    }

    /// <summary>
    /// Builds an overlay for text found at <paramref name="found"/> (window-relative). The background and text
    /// colours and the text size are measured from the window image so the patch blends in.
    /// </summary>
    public static Action<string>? Debug;

    public static OverlaySpec Build(Rule rule, IntPtr target, WindowImage img, Rectangle found, string oldText, string newText, bool fromOcr)
    {
        var area = found;
        // Accessibility rectangles cover the whole control (with its border); look inside it for the text.
        if (!fromOcr && area.Width > 12 && area.Height > 10) area.Inflate(-3, -3);
        else area.Inflate(2, 2);
        area.Intersect(new Rectangle(0, 0, img.Width, img.Height));

        var bg = ParseColor(rule.BackColor) ?? img.BorderColor(area);
        var (ink, inkColor, hasInk) = img.Ink(area, bg);
        var fg = ParseColor(rule.TextColor) ?? inkColor;

        if (!hasInk) ink = fromOcr ? found : area;
        string fontName = string.IsNullOrWhiteSpace(rule.FontName) ? "Segoe UI" : rule.FontName!;
        // Size the font so the old text, drawn in it, would be exactly as tall as the ink we measured.
        var oldM = InkMetrics(oldText, fontName);
        float fontPx = rule.FontSizePx ?? Math.Clamp(ink.Height / Math.Max(0.2f, oldM.bottom - oldM.top), 8f, Math.Max(12f, area.Height * 1.1f));
        // Text cell top that puts the old text's ink exactly where it is on screen; the new text uses the same baseline.
        int cellTop = hasInk ? (int)Math.Round(ink.Top - oldM.top * fontPx) : ink.Top + (ink.Height - (int)(fontPx * 1.2f)) / 2;
        var newM = InkMetrics(newText, fontName);

        bool centered = false;
        if (!fromOcr && hasInk)
        {
            int left = ink.Left - area.Left, right = area.Right - ink.Right;
            centered = Math.Abs(left - right) <= Math.Max(4, area.Width / 7) && left > 2;
        }

        // Cover the original ink (with a margin) and the new text's ink, and make room for longer text.
        var rect = ink;
        rect.Inflate(3, 2);
        int newTop = cellTop + (int)Math.Floor(newM.top * fontPx) - 2, newBottom = cellTop + (int)Math.Ceiling(newM.bottom * fontPx) + 2;
        rect = Rectangle.FromLTRB(rect.Left, Math.Min(rect.Top, newTop), rect.Right, Math.Max(rect.Bottom, newBottom));
        int textW;
        using (var f = new Font(fontName, fontPx, GraphicsUnit.Pixel))
            textW = TextRenderer.MeasureText(newText, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + 6;
        if (textW > rect.Width)
        {
            int grow = textW - rect.Width;
            if (centered) rect.X -= grow / 2;
            rect.Width = textW;
        }
        Debug?.Invoke($"[{(fromOcr ? "ocr" : "uia")}] \"{oldText}\"→\"{newText}\" found={found} ink={ink} hasInk={hasInk} bg={bg.Name} fg={fg.Name} font={fontPx:0.#}px ratio={oldM.top:0.00}-{oldM.bottom:0.00} rect={rect} centered={centered}");
        return new OverlaySpec(rule.Id, target, rect, img.WindowRect.Size, newText, bg, fg, fontName, fontPx, centered, cellTop - rect.Top);
    }
}
