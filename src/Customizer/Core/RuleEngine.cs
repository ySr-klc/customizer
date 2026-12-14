using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Customizer.Native;

namespace Customizer.Core;

/// <summary>
/// Background worker that applies the enabled rules to every matching window. It wakes up when windows
/// appear or change (via a WinEvent hook) and every few seconds, so customisations survive the target
/// program resetting its text.
/// </summary>
public sealed class RuleEngine : IDisposable
{
    readonly RuleStore store;
    readonly AutoResetEvent wake = new(false);
    readonly Thread worker;
    volatile bool stopping;
    volatile bool restoreRequested;
    readonly int ownPid = Environment.ProcessId;

    sealed record NativeChange(string RuleId, string Original, string Applied);
    readonly Dictionary<IntPtr, NativeChange> nativeChanges = new();
    readonly HashSet<(string, IntPtr)> onceCommandsDone = new();
    sealed record OcrCacheEntry(long Fingerprint, List<OcrLineBox> Lines, DateTime At);
    readonly Dictionary<IntPtr, OcrCacheEntry> ocrCache = new();

    public bool Enabled { get; private set; } = true;
    public event Action<List<OverlaySpec>>? OverlaysUpdated;
    public event Action<string>? Log;
    public int LastScanMs { get; private set; }
    /// <summary>What the engine is doing right now and since when (for the watchdog in the UI).</summary>
    public volatile string Step = "idle";
    public DateTime StepSince = DateTime.UtcNow;
    int lastOverlayCount = -1;
    DateTime lastDebug = DateTime.MinValue;

    void SetStep(string step) { Step = step; StepSince = DateTime.UtcNow; }

    public RuleEngine(RuleStore store)
    {
        this.store = store;
        worker = new Thread(Loop) { IsBackground = true, Name = "Customizer rule engine" };
        worker.SetApartmentState(ApartmentState.MTA);
    }

    public void Start() => worker.Start();
    public void Kick() => wake.Set();

    public void SetEnabled(bool on)
    {
        Enabled = on;
        if (!on) restoreRequested = true;
        Kick();
    }

    /// <summary>Puts back the original text of every control changed natively.</summary>
    public void RestoreAll() { restoreRequested = true; Kick(); }

    void Loop()
    {
        while (!stopping)
        {
            wake.WaitOne(Math.Max(300, store.Settings.ScanIntervalMs));
            if (stopping) break;
            Thread.Sleep(100); // let bursts of window events settle
            wake.Reset();
            try
            {
                if (restoreRequested) { restoreRequested = false; RestoreNative(_ => true); }
                var sw = Stopwatch.StartNew();
                bool debugNow = store.Settings.DebugLog && DateTime.UtcNow - lastDebug > TimeSpan.FromSeconds(10);
                if (debugNow) lastDebug = DateTime.UtcNow;
                OverlaySpec.Debug = debugNow ? Log : null;
                var specs = Enabled ? ScanOnce() : new List<OverlaySpec>();
                LastScanMs = (int)sw.ElapsedMilliseconds;
                SetStep("idle");
                if (specs.Count != lastOverlayCount || debugNow)
                {
                    lastOverlayCount = specs.Count;
                    Log?.Invoke($"{specs.Count} painted text patch(es) after a {LastScanMs} ms check");
                }
                OverlaysUpdated?.Invoke(specs);
            }
            catch (Exception ex) { Log?.Invoke("Engine error: " + ex.Message); }
        }
    }

    bool Excluded(IntPtr top)
    {
        var ex = store.Settings.Exclusions;
        if (ex.Count == 0) return false;
        var proc = Win.ProcessName(top);
        var cls = Win.ClassName(top);
        return ex.Any(p => TextMatch.Wildcard(p, proc) || TextMatch.Wildcard(p, proc + ".exe") || TextMatch.Wildcard(p, cls));
    }

    static bool TopMatches(Rule r, IntPtr top)
    {
        if (!string.IsNullOrEmpty(r.ProcessName))
        {
            var p = Win.ProcessName(top);
            var want = r.ProcessName!.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? r.ProcessName[..^4] : r.ProcessName;
            if (!TextMatch.Wildcard(want, p)) return false;
        }
        if (!string.IsNullOrEmpty(r.WindowTitle) && !TextMatch.Wildcard(r.WindowTitle, Win.Title(top))) return false;
        return true;
    }

    List<OverlaySpec> ScanOnce()
    {
        var rules = store.Snapshot().Where(r => r.Enabled).ToList();
        var activeIds = rules.Select(r => r.Id).ToHashSet();
        RestoreNative(c => !activeIds.Contains(c.RuleId));
        var specs = new List<OverlaySpec>();
        if (rules.Count == 0) return specs;

        var tops = Win.TopWindows(includeHidden: true)
            .Where(h => Win.ProcessId(h) != ownPid)
            .ToList();
        var images = new Dictionary<IntPtr, WindowImage?>();
        var excluded = new Dictionary<IntPtr, bool>();
        try
        {
            foreach (var rule in rules)
            {
                foreach (var top in tops)
                {
                    bool visible = Win32.IsWindowVisible(top);
                    if (!visible && (rule.Commands & WindowCommand.Show) == 0) continue;
                    if (!visible && Win.Title(top).Length == 0) continue;
                    if (!TopMatches(rule, top)) continue;
                    if (!excluded.TryGetValue(top, out var isEx)) excluded[top] = isEx = Excluded(top);
                    if (isEx) continue;

                    bool handled = false;
                    var where = $"rule \"{rule.Name}\" in \"{Win.Title(top)}\"";
                    SetStep("native check, " + where);
                    if (rule.Method is ChangeMethod.Auto or ChangeMethod.Native)
                        handled = ApplyNative(rule, top);

                    if (handled || !rule.ChangesText || string.IsNullOrEmpty(rule.OriginalText) || !Win.IsShowing(top))
                        continue;

                    if (rule.Method is ChangeMethod.Auto or ChangeMethod.Accessibility)
                    {
                        SetStep("accessibility search, " + where);
                        var hits = UiaLocator.Find(top, rule);
                        if (hits.Count > 0)
                        {
                            SetStep("capture, " + where);
                            var img = GetImage(top, images);
                            SetStep("measuring text, " + where);
                            if (img != null)
                                foreach (var h in hits)
                                {
                                    var rel = h.Rect;
                                    rel.Offset(-img.WindowRect.X, -img.WindowRect.Y);
                                    specs.Add(OverlaySpec.Build(rule, top, img, rel, h.Text, TextMatch.Apply(rule, h.Text), fromOcr: false));
                                }
                            handled = true;
                        }
                    }

                    if (!handled && rule.Method is ChangeMethod.Auto or ChangeMethod.Ocr)
                    {
                        SetStep("capture, " + where);
                        var img = GetImage(top, images);
                        if (img == null) continue;
                        SetStep("OCR, " + where);
                        var lines = OcrLines(top, img);
                        foreach (var hit in OcrLocator.FindRuns(lines, rule))
                        {
                            // For exact matches show the rule's own spelling rather than what OCR read.
                            var basis = rule.TextMatch == MatchMode.Exact ? rule.OriginalText! : hit.Text;
                            specs.Add(OverlaySpec.Build(rule, top, img, hit.Rect, hit.Text, TextMatch.Apply(rule, basis), fromOcr: true));
                        }
                    }
                }
            }
        }
        finally
        {
            foreach (var img in images.Values) img?.Dispose();
        }

        // Forget windows that no longer exist.
        foreach (var h in ocrCache.Keys.Where(h => !Win32.IsWindow(h)).ToList()) ocrCache.Remove(h);
        foreach (var h in nativeChanges.Keys.Where(h => !Win32.IsWindow(h)).ToList()) nativeChanges.Remove(h);
        onceCommandsDone.RemoveWhere(k => !Win32.IsWindow(k.Item2));
        return specs;
    }

    static WindowImage? GetImage(IntPtr top, Dictionary<IntPtr, WindowImage?> images)
    {
        if (!images.TryGetValue(top, out var img)) images[top] = img = WindowImage.Capture(top);
        return img;
    }

    List<OcrLineBox> OcrLines(IntPtr top, WindowImage img)
    {
        long fp = img.Fingerprint();
        if (ocrCache.TryGetValue(top, out var c) && c.Fingerprint == fp) return c.Lines;
        // OCR is the expensive path: don't re-run it more than about once a second per window.
        if (c != null && (DateTime.UtcNow - c.At).TotalMilliseconds < 1000) return c.Lines;
        var lines = OcrLocator.Recognize(img.Bitmap);
        ocrCache[top] = new OcrCacheEntry(fp, lines, DateTime.UtcNow);
        return lines;
    }

    static bool AncestorTextMatches(string pattern, IntPtr h)
    {
        for (var p = Win32.GetParent(h); p != IntPtr.Zero; p = Win32.GetParent(p))
            if (TextMatch.Wildcard(pattern, Win.Title(p))) return true;
        return false;
    }

    /// <summary>Applies the rule to classic Win32 controls. Returns true if a matching control was found.</summary>
    bool ApplyNative(Rule rule, IntPtr top)
    {
        var candidates = new List<IntPtr> { top };
        if (rule.HasControlCriteria) candidates.AddRange(Win.Descendants(top));
        bool any = false;
        foreach (var h in candidates)
        {
            bool isTop = h == top;
            if (!string.IsNullOrEmpty(rule.ClassName) && !TextMatch.Wildcard(rule.ClassName, Win.ClassName(h))) continue;
            if (rule.ControlId.HasValue && (isTop || Win32.GetDlgCtrlID(h) != rule.ControlId.Value)) continue;
            if (!string.IsNullOrEmpty(rule.ParentText) && !AncestorTextMatches(rule.ParentText!, h)) continue;

            string current = isTop ? Win.Title(h) : Win.Text(h);
            bool alreadyOurs = nativeChanges.TryGetValue(h, out var prev) && prev.RuleId == rule.Id && prev.Applied == current;
            if (!alreadyOurs)
            {
                if (!string.IsNullOrEmpty(rule.OriginalText) && !TextMatch.Matches(rule, current)) continue;
                // A rule without text criteria that only targets the top window and changes text: only apply to the top.
                if (rule.ChangesText)
                {
                    var target = TextMatch.Apply(rule, current);
                    if (target != current && Win.SetText(h, target))
                    {
                        var original = prev != null && prev.Applied == current ? prev.Original : current;
                        nativeChanges[h] = new NativeChange(rule.Id, original, target);
                        Log?.Invoke($"Changed \"{current}\" → \"{target}\" in {Win.ProcessName(h)} ({Win.ClassName(h)})");
                    }
                }
            }
            ApplyCommands(rule, h);
            any = true;
        }
        return any;
    }

    void ApplyCommands(Rule rule, IntPtr h)
    {
        var c = rule.Commands;
        if (c == WindowCommand.None) return;
        if ((c & WindowCommand.Enable) != 0 && !Win32.IsWindowEnabled(h)) Win32.EnableWindow(h, true);
        if ((c & WindowCommand.Disable) != 0 && Win32.IsWindowEnabled(h)) Win32.EnableWindow(h, false);
        if ((c & WindowCommand.Show) != 0 && !Win32.IsWindowVisible(h)) Win32.ShowWindowAsync(h, Win32.SW_SHOWNOACTIVATE);
        if ((c & WindowCommand.Hide) != 0 && Win32.IsWindowVisible(h)) Win32.ShowWindowAsync(h, Win32.SW_HIDE);
        if ((c & WindowCommand.StayOnTop) != 0 && !Win.IsTopMost(h))
            Win32.SetWindowPos(h, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        // One-shot commands: only once per window, otherwise the user could never restore it.
        if ((c & (WindowCommand.Minimize | WindowCommand.Maximize | WindowCommand.Close)) != 0 && onceCommandsDone.Add((rule.Id, h)))
        {
            if ((c & WindowCommand.Minimize) != 0) Win32.ShowWindowAsync(h, Win32.SW_MINIMIZE);
            if ((c & WindowCommand.Maximize) != 0) Win32.ShowWindowAsync(h, Win32.SW_MAXIMIZE);
            if ((c & WindowCommand.Close) != 0) Win32.PostMessage(h, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    void RestoreNative(Func<NativeChange, bool> which)
    {
        foreach (var (h, c) in nativeChanges.ToList())
        {
            if (!which(c)) continue;
            nativeChanges.Remove(h);
            if (!Win32.IsWindow(h)) continue;
            bool isTop = Win.Root(h) == h;
            var current = isTop ? Win.Title(h) : Win.Text(h);
            if (current == c.Applied)
            {
                Win.SetText(h, c.Original);
                Log?.Invoke($"Restored \"{c.Original}\"");
            }
        }
    }

    public void Dispose()
    {
        stopping = true;
        wake.Set();
        if (worker.IsAlive) worker.Join(3000);
        // Leave other programs as we found them.
        try { RestoreNative(_ => true); } catch { }
    }
}
