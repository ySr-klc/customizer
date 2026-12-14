using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using Customizer.Native;

namespace Customizer.Core;

/// <summary>Convenience wrappers around Win32 window functions that work across processes.</summary>
public static class Win
{
    static readonly ConcurrentDictionary<int, string> ProcessNames = new();

    public static string ClassName(IntPtr h)
    {
        var sb = new StringBuilder(256);
        Win32.GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Window/caption text read without sending messages (never blocks).</summary>
    public static string Title(IntPtr h)
    {
        var sb = new StringBuilder(1024);
        Win32.InternalGetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Control text read with WM_GETTEXT (works for edit boxes and controls in other processes).</summary>
    public static string Text(IntPtr h, uint timeoutMs = 300)
    {
        if (Win32.SendMessageTimeout(h, Win32.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero, Win32.SMTO_ABORTIFHUNG, timeoutMs, out var len) == IntPtr.Zero)
            return Title(h);
        int n = (int)Math.Min(len.ToInt64(), 64 * 1024);
        if (n <= 0) return "";
        var sb = new StringBuilder(n + 1);
        if (Win32.SendMessageTimeoutSb(h, Win32.WM_GETTEXT, (IntPtr)(n + 1), sb, Win32.SMTO_ABORTIFHUNG, timeoutMs, out _) == IntPtr.Zero)
            return Title(h);
        return sb.ToString();
    }

    public static bool SetText(IntPtr h, string text) =>
        Win32.SendMessageTimeoutStr(h, Win32.WM_SETTEXT, IntPtr.Zero, text, Win32.SMTO_ABORTIFHUNG, 1000, out _) != IntPtr.Zero;

    public static int ProcessId(IntPtr h)
    {
        Win32.GetWindowThreadProcessId(h, out int pid);
        return pid;
    }

    public static string ProcessName(IntPtr h)
    {
        int pid = ProcessId(h);
        if (pid == 0) return "";
        return ProcessNames.GetOrAdd(pid, p =>
        {
            try { using var proc = Process.GetProcessById(p); return proc.ProcessName; }
            catch { return ""; }
        });
    }

    public static void ForgetProcess(int pid) => ProcessNames.TryRemove(pid, out _);

    public static Rectangle Rect(IntPtr h) => Win32.GetWindowRect(h, out var r) ? r.ToRectangle() : Rectangle.Empty;

    public static IntPtr Root(IntPtr h) => Win32.GetAncestor(h, Win32.GA_ROOT);

    public static bool IsChild(IntPtr h) => (Win32.GetWindowLongPtr(h, Win32.GWL_STYLE).ToInt64() & Win32.WS_CHILD) != 0;

    public static bool IsTopMost(IntPtr h) => (Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE).ToInt64() & Win32.WS_EX_TOPMOST) != 0;

    public static bool IsCloaked(IntPtr h) =>
        Win32.DwmGetWindowAttribute(h, Win32.DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0;

    /// <summary>True if the window is on screen right now (visible, not minimised, not on another virtual desktop).</summary>
    public static bool IsShowing(IntPtr h) => Win32.IsWindowVisible(h) && !Win32.IsIconic(h) && !IsCloaked(h);

    public static List<IntPtr> TopWindows(bool includeHidden)
    {
        var list = new List<IntPtr>();
        Win32.EnumWindows((h, _) =>
        {
            if (includeHidden || Win32.IsWindowVisible(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static List<IntPtr> Descendants(IntPtr parent)
    {
        var list = new List<IntPtr>();
        Win32.EnumChildWindows(parent, (h, _) => { list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// Finds the most specific window under a screen point. Unlike WindowFromPoint this also finds
    /// disabled controls and looks through group boxes.
    /// </summary>
    public static IntPtr DeepestWindowAt(Point screen, IntPtr ignore = default)
    {
        IntPtr h = Win32.WindowFromPoint(new POINT(screen.X, screen.Y));
        if (h == IntPtr.Zero) return h;
        // If WindowFromPoint landed on a child, start from its parent so siblings (e.g. a disabled button
        // inside a group box) are considered too.
        if (IsChild(h))
        {
            var p = Win32.GetParent(h);
            if (p != IntPtr.Zero) h = p;
        }
        for (int depth = 0; depth < 32; depth++)
        {
            IntPtr best = IntPtr.Zero;
            long bestArea = long.MaxValue;
            for (var c = Win32.GetWindow(h, Win32.GW_CHILD); c != IntPtr.Zero; c = Win32.GetWindow(c, Win32.GW_HWNDNEXT))
            {
                if (c == ignore || !Win32.IsWindowVisible(c)) continue;
                var r = Rect(c);
                if (!r.Contains(screen)) continue;
                long area = (long)r.Width * r.Height;
                // Prefer smaller windows; group boxes are big frames, so the control inside wins.
                if (area < bestArea) { best = c; bestArea = area; }
            }
            if (best == IntPtr.Zero) break;
            h = best;
        }
        return h;
    }

    public static string Describe(IntPtr h) => h == IntPtr.Zero ? "(none)" : $"0x{h.ToInt64():X8}";
}
