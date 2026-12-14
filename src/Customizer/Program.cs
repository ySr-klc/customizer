using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Customizer.Core;
using Customizer.Native;
using Customizer.UI;

namespace Customizer;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        bool tray = args.Any(a => a.Equals("/tray", StringComparison.OrdinalIgnoreCase) || a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        bool elevatedRestart = args.Any(a => a.Equals("/elevated", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(false, @"Local\Customizer2.0.SingleInstance");
        bool owned;
        try { owned = mutex.WaitOne(elevatedRestart ? 8000 : 0); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned)
        {
            // Already running: ask the running copy to show itself.
            Win32.PostMessage(Win32.HWND_BROADCAST, MainForm.ShowMessage, IntPtr.Zero, IntPtr.Zero);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => MessageBox.Show(e.Exception.Message, "Customizer 2.0 — error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        var store = new RuleStore();
        try { store.Load(); }
        catch (Exception ex)
        {
            MessageBox.Show("Could not read the saved rules (they were left untouched):\n" + ex.Message, "Customizer 2.0", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Application.Run(new MainForm(store, tray));
        mutex.ReleaseMutex();
        return 0;
    }
}
