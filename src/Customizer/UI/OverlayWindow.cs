using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Customizer.Core;
using Customizer.Native;

namespace Customizer.UI;

/// <summary>
/// A small click-through window that paints replacement text over another program's text. It is owned by
/// the target window so it stays in the right place in the z-order.
/// </summary>
sealed class OverlayWindow : Form
{
    public OverlaySpec Spec { get; private set; }
    Font font;
    bool owned;

    public OverlayWindow(OverlaySpec spec)
    {
        Spec = spec;
        font = new Font(spec.FontName, spec.FontPx, GraphicsUnit.Pixel);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = spec.Back;
        Bounds = new Rectangle(-32000, -32000, spec.RelRect.Width, spec.RelRect.Height);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style = Win32.WS_POPUP;
            // Owner = the target window (WinForms would otherwise use its own hidden taskbar-owner window).
            if (Spec != null) cp.Parent = Spec.Target;
            cp.ExStyle |= Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win32.SetLayeredWindowAttributes(Handle, 0, 255, Win32.LWA_ALPHA);
        // Not excluded from capture on purpose: screenshots and screen recordings should show the new text.
        // Customizer's own OCR captures the target with PrintWindow, which never includes this overlay.
        // Become an owned window of the target so we move with it in the z-order. If that is refused
        // (e.g. the target runs as administrator) fall back to always-on-top.
        Win32.SetWindowLongPtr(Handle, Win32.GWLP_HWNDPARENT, Spec.Target);
        owned = Win32.GetWindowLongPtr(Handle, Win32.GWLP_HWNDPARENT) == Spec.Target;
        if (!owned) Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    public void Update(OverlaySpec spec)
    {
        bool fontChanged = spec.FontName != Spec.FontName || Math.Abs(spec.FontPx - Spec.FontPx) > 0.5f;
        Spec = spec;
        if (fontChanged) { font.Dispose(); font = new Font(spec.FontName, spec.FontPx, GraphicsUnit.Pixel); }
        BackColor = spec.Back;
        Invalidate();
    }

    /// <summary>Moves the overlay to follow its target window. Returns false if the target is gone.</summary>
    public bool Track()
    {
        if (!IsHandleCreated || IsDisposed || !Win32.IsWindow(Spec.Target)) return false;
        if (owned && Win32.GetWindowLongPtr(Handle, Win32.GWLP_HWNDPARENT) != Spec.Target)
            Win32.SetWindowLongPtr(Handle, Win32.GWLP_HWNDPARENT, Spec.Target);
        var wr = Win.Rect(Spec.Target);
        bool show = Win.IsShowing(Spec.Target) && wr.Size == Spec.WindowSize;
        if (show)
        {
            // Hide when another window (or one of the target's own popups) covers the spot.
            var center = new Point(wr.X + Spec.RelRect.X + Spec.RelRect.Width / 2, wr.Y + Spec.RelRect.Y + Spec.RelRect.Height / 2);
            var under = Win.Root(Win32.WindowFromPoint(new POINT(center.X, center.Y)));
            show = under == Spec.Target;
        }
        if (show)
        {
            var r = Spec.RelRect;
            r.Offset(wr.Location);
            Win32.SetWindowPos(Handle, IntPtr.Zero, r.X, r.Y, r.Width, r.Height,
                Win32.SWP_NOACTIVATE | Win32.SWP_NOZORDER | Win32.SWP_NOOWNERZORDER | Win32.SWP_SHOWWINDOW);
        }
        else if (Visible || Win32.IsWindowVisible(Handle))
        {
            Win32.ShowWindow(Handle, Win32.SW_HIDE);
        }
        return true;
    }

    public bool WindowSizeChanged => Win32.IsWindow(Spec.Target) && Win.Rect(Spec.Target).Size != Spec.WindowSize;

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Spec.Back);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.NoClipping;
        flags |= Spec.Centered ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
        var r = new Rectangle(Spec.Centered ? 0 : 3, Spec.TextY, ClientSize.Width - (Spec.Centered ? 0 : 3), ClientSize.Height - Spec.TextY + 50);
        TextRenderer.DrawText(e.Graphics, Spec.Text, font, r, Spec.Fore, Spec.Back, flags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) font.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Keeps the set of overlay windows in line with what the engine computed, and moves them with their targets.</summary>
sealed class OverlayManager : IDisposable
{
    readonly List<OverlayWindow> live = new();
    readonly Timer timer = new() { Interval = 30 };
    readonly Action requestRescan;

    public int Count => live.Count;

    public OverlayManager(Action requestRescan)
    {
        this.requestRescan = requestRescan;
        timer.Tick += (_, _) => TrackAll();
        timer.Start();
    }

    public void Apply(List<OverlaySpec> specs)
    {
        var unused = new List<OverlayWindow>(live);
        var keep = new List<OverlayWindow>();
        foreach (var spec in specs)
        {
            // Reuse the nearest existing overlay for the same rule and window to avoid flicker.
            var match = unused
                .Where(o => o.Spec.RuleId == spec.RuleId && o.Spec.Target == spec.Target)
                .OrderBy(o => Math.Abs(o.Spec.RelRect.X - spec.RelRect.X) + Math.Abs(o.Spec.RelRect.Y - spec.RelRect.Y))
                .FirstOrDefault(o => Math.Abs(o.Spec.RelRect.X - spec.RelRect.X) + Math.Abs(o.Spec.RelRect.Y - spec.RelRect.Y) < 40);
            if (match != null)
            {
                unused.Remove(match);
                match.Update(spec);
                keep.Add(match);
            }
            else
            {
                var w = new OverlayWindow(spec);
                w.CreateControl();
                _ = w.Handle;
                keep.Add(w);
            }
        }
        foreach (var o in unused) o.Dispose();
        live.Clear();
        live.AddRange(keep);
        TrackAll();
    }

    void TrackAll()
    {
        bool rescan = false;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var o = live[i];
            if (!o.Track()) { o.Dispose(); live.RemoveAt(i); continue; }
            if (o.WindowSizeChanged) rescan = true;
        }
        if (rescan) requestRescan();
    }

    public void Clear()
    {
        foreach (var o in live) o.Dispose();
        live.Clear();
    }

    public void Dispose()
    {
        timer.Dispose();
        Clear();
    }
}
