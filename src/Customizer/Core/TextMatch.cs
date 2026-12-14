using System;
using System.Text.RegularExpressions;

namespace Customizer.Core;

public static class TextMatch
{
    public static string StripMnemonic(string s) => s.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");

    public static string WildcardToRegex(string pattern) =>
        "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";

    public static bool Wildcard(string? pattern, string value)
    {
        if (string.IsNullOrEmpty(pattern)) return true;
        if (pattern.IndexOfAny(new[] { '*', '?' }) < 0)
            return string.Equals(pattern, value, StringComparison.CurrentCultureIgnoreCase);
        return Regex.IsMatch(value, WildcardToRegex(pattern), RegexOptions.IgnoreCase | RegexOptions.Singleline);
    }

    static StringComparison Cmp(Rule r) => r.IgnoreCase ? StringComparison.CurrentCultureIgnoreCase : StringComparison.CurrentCulture;
    static RegexOptions Opt(Rule r) => (r.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None) | RegexOptions.Singleline;

    /// <summary>Does <paramref name="text"/> match the rule's original text? (Blank original text matches anything.)</summary>
    public static bool Matches(Rule r, string text)
    {
        if (string.IsNullOrEmpty(r.OriginalText)) return true;
        return MatchesRaw(r, text) || (text.Contains('&') && MatchesRaw(r, StripMnemonic(text)));
    }

    static bool MatchesRaw(Rule r, string text)
    {
        var o = r.OriginalText!;
        try
        {
            return r.TextMatch switch
            {
                MatchMode.Exact => string.Equals(text.Trim(), o.Trim(), Cmp(r)),
                MatchMode.Contains => text.Contains(o, Cmp(r)),
                MatchMode.Wildcard => Regex.IsMatch(text, WildcardToRegex(o), Opt(r)),
                MatchMode.Regex => Regex.IsMatch(text, o, Opt(r)),
                _ => false,
            };
        }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Computes the new text for a control currently showing <paramref name="current"/>.</summary>
    public static string Apply(Rule r, string current)
    {
        var n = r.NewText ?? "";
        switch (r.Action)
        {
            case TextAction.None: return current;
            case TextAction.ReplaceAll: return n;
            case TextAction.Prepend: return n + current;
            case TextAction.Append: return current + n;
            case TextAction.ReplaceMatch:
                if (string.IsNullOrEmpty(r.OriginalText)) return n;
                var src = current;
                if (!MatchesRaw(r, src) && src.Contains('&')) src = StripMnemonic(src);
                try
                {
                    return r.TextMatch switch
                    {
                        MatchMode.Exact => n,
                        MatchMode.Contains => src.Replace(r.OriginalText, n, Cmp(r)),
                        MatchMode.Wildcard => Regex.Replace(src, WildcardToRegex(r.OriginalText).Trim('^', '$'), n, Opt(r)),
                        MatchMode.Regex => Regex.Replace(src, r.OriginalText, n, Opt(r)),
                        _ => n,
                    };
                }
                catch (ArgumentException) { return n; }
            default: return current;
        }
    }

    public static int Levenshtein(string a, string b)
    {
        var d = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) d[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int prev = d[0];
            d[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int tmp = d[j];
                d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = tmp;
            }
        }
        return d[b.Length];
    }
}
