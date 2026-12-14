using System;
using Customizer.Native;

namespace Customizer.Core;

/// <summary>
/// Listens system-wide for windows being created, shown, renamed or activated (no DLL injection needed:
/// out-of-context WinEvents work with 32- and 64-bit programs). Must be created on a thread with a message loop.
/// </summary>
public sealed class WindowWatcher : IDisposable
{
    readonly Win32.WinEventDelegate callback;
    readonly IntPtr hookObjects, hookForeground;
    readonly Action onChange;

    public WindowWatcher(Action onChange)
    {
        this.onChange = onChange;
        callback = OnEvent;
        uint flags = Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS;
        hookObjects = Win32.SetWinEventHook(Win32.EVENT_OBJECT_CREATE, Win32.EVENT_OBJECT_NAMECHANGE, IntPtr.Zero, callback, 0, 0, flags);
        hookForeground = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, callback, 0, 0, flags);
    }

    void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero) return;
        switch (ev)
        {
            case Win32.EVENT_SYSTEM_FOREGROUND:
                onChange();
                break;
            case Win32.EVENT_OBJECT_CREATE:
            case Win32.EVENT_OBJECT_SHOW:
            case Win32.EVENT_OBJECT_NAMECHANGE:
                if (idObject == 0) onChange(); // OBJID_WINDOW: a real window, not a caret/cursor etc.
                break;
        }
    }

    public void Dispose()
    {
        if (hookObjects != IntPtr.Zero) Win32.UnhookWinEvent(hookObjects);
        if (hookForeground != IntPtr.Zero) Win32.UnhookWinEvent(hookForeground);
    }
}
