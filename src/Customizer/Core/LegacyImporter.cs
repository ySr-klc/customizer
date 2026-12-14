using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Customizer.Core;

/// <summary>
/// Reads the data files of the original "The Customiser" (Wanga International, 1999):
/// MESSAGE.LST (saved actions) and EXCLUDE.LST, whose fields are separated by "|WI|".
/// </summary>
public static class LegacyImporter
{
    const string Sep = "|WI|";
    const int MessageFields = 15;

    static Encoding AnsiEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage); }
        catch { return Encoding.GetEncoding(1252); }
    }

    static List<string[]> Records(string path, int fieldsPerRecord)
    {
        var text = File.ReadAllText(path, AnsiEncoding());
        var result = new List<string[]>();
        foreach (var line in text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split(Sep);
            if (fieldsPerRecord <= 0) { result.Add(fields); continue; }
            for (int i = 0; i + 2 <= fields.Length; i += fieldsPerRecord)
                result.Add(fields.Skip(i).Take(fieldsPerRecord).ToArray());
        }
        return result;
    }

    static string F(string[] f, int i) => i < f.Length ? f[i].Trim() : "";

    /// <summary>
    /// Field layout as observed: 0 control class, 1 original text, 2 new text, 3 parent class,
    /// 4 parent (window) text, 5 resource id, 6.. flags. Class names are not used for matching because the
    /// 1999 program's class names rarely still apply; the text, id and window title are.
    /// </summary>
    public static List<Rule> ImportMessages(string path)
    {
        var rules = new List<Rule>();
        foreach (var f in Records(path, MessageFields))
        {
            var original = F(f, 1);
            var newText = F(f, 2);
            if (original.Length == 0 && newText.Length == 0) continue;
            var r = new Rule
            {
                Name = $"Imported: {Shorten(original)} → {Shorten(newText)}",
                OriginalText = original.Length > 0 ? original : null,
                NewText = newText,
                Action = TextAction.ReplaceAll,
                // The parent text is usually the dialog title; match it loosely so every method can use it.
                WindowTitle = F(f, 4).Length > 0 ? "*" + F(f, 4) + "*" : null,
                Method = ChangeMethod.Auto,
            };
            if (int.TryParse(F(f, 5), out int id) && id != 0) r.ControlId = id;
            rules.Add(r);
        }
        return rules;
    }

    /// <summary>EXCLUDE.LST: class|WI|text|WI|width|WI|height. Returns the class names.</summary>
    public static List<string> ImportExclusions(string path) =>
        Records(path, 4).Select(f => F(f, 0)).Where(s => s.Length > 0).Distinct().ToList();

    static string Shorten(string s) => s.Length <= 24 ? s : s[..21] + "...";
}
