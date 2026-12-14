using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Customizer.Native;

namespace Customizer.UI;

/// <summary>Red frame drawn around the window or text under the crosshair. Click-through and never captured.</summary>
sealed class HighlightFrame : Form
{
    const int Thickness = 3;

    public HighlightFrame()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Red;
        TopMost = true;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win32.SetLayeredWindowAttributes(Handle, 0, 255, Win32.LWA_ALPHA);
        Win32.SetWindowDisplayAffinity(Handle, Win32.WDA_EXCLUDEFROMCAPTURE);
    }

    public void ShowAt(Rectangle r, Color color)
    {
        if (r.Width <= 0 || r.Height <= 0) { HideFrame(); return; }
        r.Inflate(Thickness, Thickness);
        BackColor = color;
        var outer = new Rectangle(0, 0, r.Width, r.Height);
        var inner = Rectangle.Inflate(outer, -Thickness, -Thickness);
        var region = new Region(outer);
        if (inner.Width > 0 && inner.Height > 0) region.Exclude(inner);
        var old = Region;
        Region = region;
        old?.Dispose();
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, r.X, r.Y, r.Width, r.Height, Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    public void HideFrame()
    {
        if (IsHandleCreated) Win32.ShowWindow(Handle, Win32.SW_HIDE);
    }
}

/// <summary>The crosshair "finder tool": press on it, drag over any window, release to select.</summary>
sealed class CrosshairPicker : Control
{
    bool dragging;
    public event Action<Point>? Moving;
    public event Action<Point>? Picked;

    public CrosshairPicker()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Size = new Size(56, 56);
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? SystemColors.Control);
        var r = new Rectangle(4, 4, Width - 9, Height - 9);
        using (var bg = new SolidBrush(dragging ? Color.FromArgb(230, 236, 248) : Color.White))
            g.FillEllipse(bg, r);
        using var pen = new Pen(Color.FromArgb(37, 99, 235), 2.5f);
        g.DrawEllipse(pen, r);
        if (!dragging)
        {
            int cx = Width / 2, cy = Height / 2;
            g.DrawEllipse(pen, cx - 9, cy - 9, 18, 18);
            g.DrawLine(pen, cx, r.Top + 4, cx, cy - 4);
            g.DrawLine(pen, cx, cy + 4, cx, r.Bottom - 4);
            g.DrawLine(pen, r.Left + 4, cy, cx - 4, cy);
            g.DrawLine(pen, cx + 4, cy, r.Right - 4, cy);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        dragging = true;
        Capture = true;
        Cursor.Current = Cursors.Cross;
        Cursor = Cursors.Cross;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) return;
        Cursor.Current = Cursors.Cross;
        Moving?.Invoke(PointToScreen(e.Location));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging) return;
        dragging = false;
        Capture = false;
        Cursor = Cursors.Hand;
        Invalidate();
        Picked?.Invoke(PointToScreen(e.Location));
    }
}
