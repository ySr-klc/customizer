using System;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Customizer.Core;

public enum TextAction
{
    [Description("Don't change text")] None,
    [Description("Replace the whole text")] ReplaceAll,
    [Description("Replace only the matched part")] ReplaceMatch,
    [Description("Put new text in front")] Prepend,
    [Description("Put new text after")] Append,
}

public enum MatchMode { Exact, Contains, Wildcard, Regex }

public enum ChangeMethod
{
    /// <summary>Native first, then Accessibility, then OCR.</summary>
    Auto,
    /// <summary>Real change of a classic Win32 control's text (WM_SETTEXT).</summary>
    Native,
    /// <summary>Locate text through UI Automation and paint over it.</summary>
    Accessibility,
    /// <summary>Locate text with Windows OCR and paint over it.</summary>
    Ocr,
}

[Flags]
public enum WindowCommand
{
    None = 0,
    Enable = 1,
    Disable = 2,
    Show = 4,
    Hide = 8,
    Minimize = 16,
    Maximize = 32,
    Close = 64,
    StayOnTop = 128,
}

/// <summary>One saved customisation. Blank match fields mean "any".</summary>
public sealed class Rule
{
    [Browsable(false)] public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [Category("1. General"), Description("A name for this rule.")]
    public string Name { get; set; } = "New rule";

    [Category("1. General"), Description("Turn the rule on or off.")]
    public bool Enabled { get; set; } = true;

    [Category("1. General"), Description("Only for this session: the rule is not saved to disk."), JsonIgnore, ReadOnly(true)]
    public bool SessionOnly { get; set; }

    [Category("2. Which window"), Description("Program (process) name, e.g. notepad or chrome. Wildcards * and ? allowed. Blank = any program.")]
    public string? ProcessName { get; set; }

    [Category("2. Which window"), Description("Title of the top-level window. Wildcards * and ? allowed. Blank = any.")]
    public string? WindowTitle { get; set; }

    [Category("3. Which control"), Description("Win32 class of the control, e.g. Button or Static. Wildcards allowed. Native method only.")]
    public string? ClassName { get; set; }

    [Category("3. Which control"), Description("Win32 control (resource) id. Native method only.")]
    public int? ControlId { get; set; }

    [Category("3. Which control"), Description("Text of any parent window of the control. Wildcards allowed. Native method only.")]
    public string? ParentText { get; set; }

    [Category("3. Which control"), Description("The text to look for on screen.")]
    public string? OriginalText { get; set; }

    [Category("3. Which control"), Description("How the original text is compared.")]
    public MatchMode TextMatch { get; set; } = MatchMode.Exact;

    [Category("3. Which control"), Description("Ignore upper/lower case differences.")]
    public bool IgnoreCase { get; set; } = true;

    [Category("4. Change"), Description("What to do with the text.")]
    public TextAction Action { get; set; } = TextAction.ReplaceAll;

    [Category("4. Change"), Description("The new text.")]
    public string? NewText { get; set; }

    [Category("4. Change"), Description("Auto tries Native, then Accessibility, then OCR.")]
    public ChangeMethod Method { get; set; } = ChangeMethod.Auto;

    [Category("4. Change"), Description("Also do these to the matched window/control (e.g. Enable a greyed-out button).")]
    public WindowCommand Commands { get; set; } = WindowCommand.None;

    [Category("5. Overlay look"), Description("Font for painted text. Blank = Segoe UI.")]
    public string? FontName { get; set; }

    [Category("5. Overlay look"), Description("Font size in pixels. Blank = match the original text.")]
    public float? FontSizePx { get; set; }

    [Category("5. Overlay look"), Description("Text colour, e.g. #000000. Blank = detect.")]
    public string? TextColor { get; set; }

    [Category("5. Overlay look"), Description("Background colour, e.g. #FFFFFF. Blank = detect.")]
    public string? BackColor { get; set; }

    [JsonIgnore, Browsable(false)]
    public bool HasControlCriteria =>
        !string.IsNullOrEmpty(ClassName) || ControlId.HasValue || !string.IsNullOrEmpty(OriginalText) || !string.IsNullOrEmpty(ParentText);

    [JsonIgnore, Browsable(false)]
    public bool ChangesText => Action != TextAction.None && NewText != null;

    public Rule Clone()
    {
        var r = (Rule)MemberwiseClone();
        return r;
    }

    public override string ToString() => Name;
}
