using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Automation;

namespace Customizer.Core;

/// <summary>Finds text in modern apps (Chrome/Edge/Electron, Qt, WPF, WinUI...) through UI Automation.</summary>
public static class UiaLocator
{
    const int MaxElements = 6000;

    static Rectangle ToRect(System.Windows.Rect r) =>
        r.IsEmpty || double.IsInfinity(r.Width) ? Rectangle.Empty : new Rectangle((int)r.X, (int)r.Y, (int)Math.Ceiling(r.Width), (int)Math.Ceiling(r.Height));

    /// <summary>Elements under <paramref name="top"/> whose name matches the rule. Rectangles are in screen pixels.</summary>
    public static List<TextHit> Find(IntPtr top, Rule rule)
    {
        var hits = new List<TextHit>();
        if (string.IsNullOrEmpty(rule.OriginalText)) return hits;
        AutomationElement root;
        try { root = AutomationElement.FromHandle(top); } catch { return hits; }

        var cache = new CacheRequest { TreeScope = TreeScope.Element | TreeScope.Descendants, AutomationElementMode = AutomationElementMode.None };
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        AutomationElementCollection all;
        try
        {
            using (cache.Activate())
                all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
        }
        catch { return hits; }

        var sw = Stopwatch.StartNew();
        int count = 0;
        foreach (AutomationElement e in all)
        {
            if (++count > MaxElements || sw.ElapsedMilliseconds > 3000) break;
            string name;
            Rectangle rect;
            try
            {
                name = e.Cached.Name ?? "";
                if (name.Length == 0 || name.Length > 2000) continue;
                if ((bool)e.GetCachedPropertyValue(AutomationElement.IsOffscreenProperty)) continue;
                rect = ToRect((System.Windows.Rect)e.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty));
            }
            catch { continue; }
            if (rect.Width < 2 || rect.Height < 2) continue;
            if (rule.TextMatch != MatchMode.Exact && rect.Height > 200) continue; // skip whole documents/panes
            if (!TextMatch.Matches(rule, name)) continue;
            hits.Add(new TextHit(name, rect));
        }

        // A button and the text inside it often both carry the name: keep the innermost one.
        return hits.Where(h => !hits.Any(o => !ReferenceEquals(o, h) && o.Text == h.Text && h.Rect.Contains(o.Rect) && o.Rect != h.Rect))
                   .GroupBy(h => (h.Text, h.Rect)).Select(g => g.First()).ToList();
    }

    public sealed record PointInfo(string Name, string ControlType, Rectangle Rect, string FrameworkId);

    public static PointInfo? ElementAt(Point screen)
    {
        try
        {
            var e = AutomationElement.FromPoint(new System.Windows.Point(screen.X, screen.Y));
            if (e == null) return null;
            var c = e.Current;
            return new PointInfo(c.Name ?? "", c.ControlType?.ProgrammaticName?.Replace("ControlType.", "") ?? "", ToRect(c.BoundingRectangle), c.FrameworkId ?? "");
        }
        catch { return null; }
    }
}
