using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Customizer.Core;

public sealed record OcrWordBox(string Text, Rectangle Rect);
public sealed record OcrLineBox(List<OcrWordBox> Words)
{
    public string Text => string.Join(" ", Words.Select(w => w.Text));
    public Rectangle Rect => Union(Words.Select(w => w.Rect));
    public static Rectangle Union(IEnumerable<Rectangle> rects) => rects.Aggregate(Rectangle.Empty, (a, b) => a.IsEmpty ? b : Rectangle.Union(a, b));
}

public sealed record TextHit(string Text, Rectangle Rect);

/// <summary>Reads text from window pixels with the OCR engine built into Windows.</summary>
public static class OcrLocator
{
    static readonly Lazy<OcrEngine?> engine = new(() =>
        OcrEngine.TryCreateFromUserProfileLanguages()
        ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US")));

    public static bool Available => engine.Value != null;
    public static string Language => engine.Value?.RecognizerLanguage.DisplayName ?? "(none)";

    public static List<OcrLineBox> Recognize(Bitmap source)
    {
        var eng = engine.Value;
        if (eng == null) return new();
        // Small UI text recognises much better when enlarged.
        int scale = source.Width * 2 <= OcrEngine.MaxImageDimension && source.Height * 2 <= OcrEngine.MaxImageDimension ? 2 : 1;
        using var bmp = new Bitmap(source.Width * scale, source.Height * scale, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = scale > 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
            g.DrawImage(source, 0, 0, bmp.Width, bmp.Height);
        }
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        byte[] bytes = new byte[data.Stride * data.Height];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        using var sb = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, bmp.Width, bmp.Height, BitmapAlphaMode.Premultiplied);
        var result = eng.RecognizeAsync(sb).AsTask().GetAwaiter().GetResult();
        var lines = new List<OcrLineBox>();
        foreach (var line in result.Lines)
        {
            var words = line.Words.Select(w => new OcrWordBox(w.Text, new Rectangle(
                (int)(w.BoundingRect.X / scale), (int)(w.BoundingRect.Y / scale),
                (int)Math.Ceiling(w.BoundingRect.Width / scale), (int)Math.Ceiling(w.BoundingRect.Height / scale)))).ToList();
            if (words.Count > 0) lines.Add(new OcrLineBox(words));
        }
        return lines;
    }

    static string Norm(string s) => Regex.Replace(s.Trim().ToLower(), @"\s+", " ");
    static string TrimPunct(string s) => s.Trim(' ', '.', ',', ':', ';', '!', '?', '"', '\'', '(', ')', '[', ']');

    /// <summary>OCR is not perfect, so exact matches tolerate a character or two of difference.</summary>
    static bool FuzzyEquals(string ocr, string wanted)
    {
        var a = TrimPunct(Norm(ocr));
        var b = TrimPunct(Norm(wanted));
        if (a == b) return true;
        if (a.Replace(" ", "") == b.Replace(" ", "")) return true;
        int allowed = b.Length >= 15 ? 2 : b.Length >= 5 ? 1 : 0;
        return Math.Abs(a.Length - b.Length) <= allowed && TextMatch.Levenshtein(a, b) <= allowed;
    }

    static bool RunMatches(Rule r, string text)
    {
        if (string.IsNullOrEmpty(r.OriginalText)) return false;
        return r.TextMatch switch
        {
            MatchMode.Exact => FuzzyEquals(text, r.OriginalText),
            MatchMode.Contains => Norm(text).Contains(Norm(r.OriginalText)),
            _ => TextMatch.Matches(r, text),
        };
    }

    /// <summary>Finds the smallest runs of words on each line that match the rule's original text.</summary>
    public static List<TextHit> FindRuns(List<OcrLineBox> lines, Rule r)
    {
        var hits = new List<TextHit>();
        int maxLen = Math.Max(1, (r.OriginalText ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Length + 2);
        foreach (var line in lines)
        {
            var w = line.Words;
            var used = new bool[w.Count];
            for (int len = 1; len <= Math.Min(w.Count, r.TextMatch == MatchMode.Exact ? maxLen : w.Count); len++)
                for (int i = 0; i + len <= w.Count; i++)
                {
                    bool free = true;
                    for (int k = i; k < i + len; k++) if (used[k]) { free = false; break; }
                    if (!free) continue;
                    var run = w.Skip(i).Take(len).ToList();
                    var text = string.Join(" ", run.Select(x => x.Text));
                    if (!RunMatches(r, text)) continue;
                    for (int k = i; k < i + len; k++) used[k] = true;
                    hits.Add(new TextHit(text, OcrLineBox.Union(run.Select(x => x.Rect))));
                }
        }
        return hits;
    }

    /// <summary>The OCR line under a point (window-relative), for the picker.</summary>
    public static TextHit? LineAt(List<OcrLineBox> lines, Point p)
    {
        foreach (var line in lines)
        {
            var rect = line.Rect;
            rect.Inflate(2, 2);
            if (rect.Contains(p)) return new TextHit(line.Text, line.Rect);
        }
        return null;
    }
}
