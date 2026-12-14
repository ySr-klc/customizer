using System;
using System.Drawing;
using System.Linq;
using Customizer.Core;
using Customizer.Native;

namespace Customizer.UI;

/// <summary>Everything known about the thing under the crosshair.</summary>
sealed class PickInfo
{
    public IntPtr Hwnd, Top;
    public Point Point;
    public string ClassName = "", Text = "", ProcessName = "", TopTitle = "", TopClass = "";
    public int ControlId;
    public Rectangle Rect;
    public bool IsTop, Enabled, Visible;
    public int ProcessId;
    public UiaLocator.PointInfo? Uia;
    public TextHit? Ocr;               // screen coordinates
    public string SuggestedText = "";
    public ChangeMethod SuggestedMethod = ChangeMethod.Native;
    public Rectangle SuggestedRect;

    /// <summary>Quick, synchronous part (Win32 only) — safe to call while dragging.</summary>
    public static PickInfo Basic(Point screen, IntPtr ignore)
    {
        var h = Win.DeepestWindowAt(screen, ignore);
        var top = Win.Root(h);
        var p = new PickInfo
        {
            Hwnd = h,
            Top = top,
            Point = screen,
            IsTop = h == top,
            ClassName = Win.ClassName(h),
            Rect = Win.Rect(h),
            Enabled = Win32.IsWindowEnabled(h),
            Visible = Win32.IsWindowVisible(h),
            ProcessName = Win.ProcessName(h),
            ProcessId = Win.ProcessId(h),
            TopTitle = Win.Title(top),
            TopClass = Win.ClassName(top),
        };
        p.ControlId = p.IsTop ? 0 : Win32.GetDlgCtrlID(h);
        p.Text = p.IsTop ? p.TopTitle : Win.Text(h, 150);
        return p;
    }

    static long Area(Rectangle r) => (long)r.Width * r.Height;

    /// <summary>Slow part: asks UI Automation and, if needed, OCR what text is under the point. Run off the UI thread.</summary>
    public void Investigate()
    {
        Uia = UiaLocator.ElementAt(Point);
        bool uiaUseful = Uia != null && Uia.Name.Trim().Length > 0 && Uia.Rect.Width > 0
                         && Area(Uia.Rect) < Area(Rect) * 0.9 && Uia.Name.Length < 300;

        if (Text.Length > 0 && (!uiaUseful || string.Equals(Uia!.Name.Trim(), TextMatch.StripMnemonic(Text).Trim(), StringComparison.CurrentCultureIgnoreCase)))
        {
            // Classic control (or a window title): change it for real.
            SuggestedText = Text;
            SuggestedMethod = ChangeMethod.Native;
            SuggestedRect = Rect;
            return;
        }
        if (uiaUseful)
        {
            SuggestedText = Uia!.Name;
            SuggestedMethod = ChangeMethod.Accessibility;
            SuggestedRect = Uia.Rect;
            return;
        }
        // Nothing reports text here: read the pixels.
        using var img = WindowImage.Capture(Top);
        if (img != null && OcrLocator.Available)
        {
            var lines = OcrLocator.Recognize(img.Bitmap);
            var rel = new Point(Point.X - img.WindowRect.X, Point.Y - img.WindowRect.Y);
            var hit = OcrLocator.LineAt(lines, rel);
            if (hit != null)
            {
                var r = hit.Rect;
                r.Offset(img.WindowRect.Location);
                Ocr = new TextHit(hit.Text, r);
                SuggestedText = hit.Text;
                SuggestedMethod = ChangeMethod.Ocr;
                SuggestedRect = r;
                return;
            }
        }
        SuggestedText = Text;
        SuggestedMethod = ChangeMethod.Auto;
        SuggestedRect = Rect;
    }

    public string[][] DetailRows()
    {
        var rows = new[]
        {
            new[] { "Handle", Win.Describe(Hwnd) },
            new[] { "Class", ClassName },
            new[] { "Control id", IsTop ? "(top-level window)" : ControlId.ToString() },
            new[] { "Text", Text },
            new[] { "Enabled / visible", $"{Enabled} / {Visible}" },
            new[] { "Position", $"{Rect.X}, {Rect.Y}  size {Rect.Width} x {Rect.Height}" },
            new[] { "Program", $"{ProcessName} (pid {ProcessId})" },
            new[] { "Main window", $"{TopTitle}  [{TopClass}]  {Win.Describe(Top)}" },
            new[] { "Accessibility name", Uia?.Name ?? "" },
            new[] { "Accessibility type", Uia == null ? "" : $"{Uia.ControlType} ({Uia.FrameworkId})" },
            new[] { "OCR text", Ocr?.Text ?? "" },
            new[] { "Suggested method", SuggestedMethod.ToString() },
        };
        return rows.Where(r => r[1] != null).ToArray();
    }
}
