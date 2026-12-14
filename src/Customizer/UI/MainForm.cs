using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;
using Customizer.Core;
using Customizer.Native;
using Registry = Microsoft.Win32.Registry;

namespace Customizer.UI;

sealed class MainForm : Form
{
    public static readonly int ShowMessage = Win32.RegisterWindowMessage("Customizer2.ShowMainWindow");

    readonly RuleStore store;
    readonly RuleEngine engine;
    readonly OverlayManager overlays;
    WindowWatcher? watcher;
    readonly HighlightFrame frame = new();
    readonly NotifyIcon tray = new();
    readonly bool startHidden;
    bool reallyClose;
    PickInfo? pick;
    IntPtr lastHover;

    // Header
    readonly CrosshairPicker picker = new();
    readonly Label hint = new() { AutoSize = true, Text = "Drag the crosshair onto any text, button or window.", Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    readonly Label hoverInfo = new() { AutoSize = true, ForeColor = Color.DimGray, Text = "" };
    readonly CheckBox enabledBox = new() { Text = "Customizer enabled", AutoSize = true, Checked = true };
    readonly Button adminButton = new() { Text = "Restart as administrator", AutoSize = true };

    // Text tab
    readonly TextBox originalBox = new() { Dock = DockStyle.Fill };
    readonly Label foundByLabel = new() { AutoSize = true, ForeColor = Color.DimGray, Text = "Pick something first." };
    readonly TextBox newTextBox = new() { Dock = DockStyle.Fill, Multiline = true, Height = 54, ScrollBars = ScrollBars.Vertical };
    readonly ComboBox actionBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
    readonly ComboBox matchBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    readonly CheckBox ignoreCaseBox = new() { Text = "Ignore case", AutoSize = true, Checked = true };
    readonly ComboBox methodBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
    readonly CheckBox limitProcess = new() { AutoSize = true, Checked = true };
    readonly CheckBox limitTitle = new() { AutoSize = true };
    readonly CheckBox limitClass = new() { AutoSize = true };
    readonly CheckBox limitId = new() { AutoSize = true };
    readonly CheckBox alsoEnable = new() { Text = "Also enable it if it is greyed out", AutoSize = true };
    readonly Button applyNowButton = new() { Text = "Apply now (this session)", AutoSize = true };
    readonly Button saveRuleButton = new() { Text = "Save as permanent rule", AutoSize = true };

    // Details tab
    readonly ListView details = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };

    // Window tab
    readonly RadioButton targetControl = new() { Text = "The selected control", AutoSize = true, Checked = true };
    readonly RadioButton targetTop = new() { Text = "Its main window", AutoSize = true };
    readonly NumericUpDown posX = Num(), posY = Num(), posW = Num(), posH = Num();
    readonly ComboBox msgBox = new() { Width = 170 };
    readonly TextBox wParamBox = new() { Width = 90, Text = "0" }, lParamBox = new() { Width = 90, Text = "0" };
    readonly Label msgResult = new() { AutoSize = true };

    // Rules tab
    readonly ListView rulesList = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, MultiSelect = true };
    bool fillingRules;

    // Settings tab
    readonly ListBox exclusionList = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly NumericUpDown intervalBox = new() { Minimum = 300, Maximum = 60000, Increment = 100, Width = 90 };
    readonly CheckBox startupBox = new() { Text = "Start with Windows (in the tray)", AutoSize = true };
    readonly CheckBox closeToTrayBox = new() { Text = "Closing the window keeps Customizer running in the tray", AutoSize = true };
    readonly TextBox logBox = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };

    readonly Label statusLabel = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0), BorderStyle = BorderStyle.None, ForeColor = Color.DimGray };
    readonly TabControl tabs = new() { Dock = DockStyle.Fill };

    static NumericUpDown Num() => new() { Minimum = -100000, Maximum = 100000, Width = 80 };

    sealed record Choice<T>(T Value, string Text) { public override string ToString() => Text; }

    static string Describe(Enum e) =>
        e.GetType().GetField(e.ToString())?.GetCustomAttributes(typeof(DescriptionAttribute), false).OfType<DescriptionAttribute>().FirstOrDefault()?.Description ?? e.ToString();

    public MainForm(RuleStore store, bool startHidden)
    {
        this.store = store;
        this.startHidden = startHidden || store.Settings.StartMinimized;
        // Everything below is laid out in 96-DPI units; WinForms scales it to the screen's DPI.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Customizer 2.0";
        Icon = AppIcon.Create(32);
        Font = new Font("Segoe UI", 9f);
        MinimumSize = new Size(720, 560);
        ClientSize = new Size(880, 640);
        StartPosition = FormStartPosition.CenterScreen;

        BuildHeader();
        BuildTextTab();
        BuildDetailsTab();
        BuildWindowTab();
        BuildRulesTab();
        BuildSettingsTab();
        Controls.Add(tabs);
        Controls.Add(statusLabel);
        Controls.SetChildIndex(tabs, 0);
        ResumeLayout(false);
        PerformLayout();

        engine = new RuleEngine(store);
        overlays = new OverlayManager(engine.Kick);
        engine.OverlaysUpdated += specs => SafeInvoke(() => { overlays.Apply(specs); UpdateStatus(); });
        engine.Log += msg => SafeInvoke(() => AppendLog(msg));
        store.Changed += () => SafeInvoke(() => { FillRules(); engine.Kick(); });

        BuildTray();
        enabledBox.Checked = store.Settings.EngineEnabled;
        engine.SetEnabled(store.Settings.EngineEnabled);
        FillRules();
        FillSettings();
        UpdateStatus();

        var watchdog = new Timer { Interval = 5000 };
        string lastWarned = "";
        watchdog.Tick += (_, _) =>
        {
            var busy = DateTime.UtcNow - engine.StepSince;
            var step = engine.Step;
            if (step != "idle" && busy.TotalSeconds > 8 && step != lastWarned)
            {
                lastWarned = step;
                AppendLog($"Still busy after {busy.TotalSeconds:0} s: {step}");
            }
        };
        watchdog.Start();
    }

    void SafeInvoke(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        watcher ??= new WindowWatcher(engine.Kick);
        engine.Start();
        AppendLog($"Customizer 2.0 started. Data folder: {store.DataDir}");
        AppendLog(OcrLocator.Available ? $"Text recognition (OCR) language: {OcrLocator.Language}" : "Windows text recognition (OCR) is not available on this PC.");
        if (!IsAdmin()) AppendLog("Not running as administrator: windows of programs started as administrator can't be changed.");
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // DPI scaling enlarges auto-sized buttons on top of their own sizing; let them size to their text again.
        void Fix(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Button b && b.AutoSize) b.Size = new Size(1, 1);
                Fix(c);
            }
        }
        Fix(this);
    }

    protected override void SetVisibleCore(bool value)
    {
        if (startHidden && !IsHandleCreated)
        {
            CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    // ---------------------------------------------------------------- header

    void BuildHeader()
    {
        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Padding = new Padding(8, 8, 8, 4) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        hint.MaximumSize = new Size(560, 0);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var texts = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        texts.Controls.Add(hint);
        texts.Controls.Add(hoverInfo);
        var right = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        right.Controls.Add(enabledBox);
        right.Controls.Add(adminButton);
        adminButton.Visible = !IsAdmin();
        header.Controls.Add(picker, 0, 0);
        header.Controls.Add(texts, 1, 0);
        header.Controls.Add(right, 2, 0);
        Controls.Add(header);

        picker.Moving += OnPickerMoving;
        picker.Picked += OnPicked;
        enabledBox.CheckedChanged += (_, _) => SetEngineEnabled(enabledBox.Checked);
        adminButton.Click += (_, _) => RestartAsAdmin();
    }

    void OnPickerMoving(Point pt)
    {
        var h = Win.DeepestWindowAt(pt, frame.IsHandleCreated ? frame.Handle : IntPtr.Zero);
        if (h == lastHover) return;
        lastHover = h;
        if (Win.ProcessId(h) == Environment.ProcessId) { frame.HideFrame(); hoverInfo.Text = ""; return; }
        frame.ShowAt(Win.Rect(h), Color.Red);
        var cls = Win.ClassName(h);
        var text = Win.Root(h) == h ? Win.Title(h) : Win.Text(h, 100);
        hoverInfo.Text = $"{Win.ProcessName(h)}  ·  {cls}  ·  \"{Trim(text, 60)}\"";
    }

    async void OnPicked(Point pt)
    {
        frame.HideFrame();
        lastHover = IntPtr.Zero;
        var info = PickInfo.Basic(pt, frame.IsHandleCreated ? frame.Handle : IntPtr.Zero);
        if (info.ProcessId == Environment.ProcessId) { hoverInfo.Text = "That is Customizer itself — pick another window."; return; }
        hoverInfo.Text = "Looking for text under the crosshair…";
        UseWaitCursor = true;
        try
        {
            await Task.Run(info.Investigate);
        }
        catch (Exception ex) { AppendLog("Inspect failed: " + ex.Message); }
        finally { UseWaitCursor = false; }
        ShowPick(info);
        // Show briefly what was found.
        frame.ShowAt(info.SuggestedRect, Color.LimeGreen);
        var t = new Timer { Interval = 1200 };
        t.Tick += (_, _) => { t.Dispose(); frame.HideFrame(); };
        t.Start();
    }

    void ShowPick(PickInfo info)
    {
        pick = info;
        hoverInfo.Text = $"Selected: {info.ProcessName}  ·  \"{Trim(info.SuggestedText, 70)}\"";
        originalBox.Text = info.SuggestedText;
        if (newTextBox.Text.Length == 0) newTextBox.Text = info.SuggestedText;
        SelectMethod(info.SuggestedMethod == ChangeMethod.Auto ? ChangeMethod.Auto : info.SuggestedMethod);
        foundByLabel.Text = info.SuggestedMethod switch
        {
            ChangeMethod.Native => "Found as a classic Windows control: the text will really be changed.",
            ChangeMethod.Accessibility => "Found through accessibility (modern app): the new text is painted over the old one.",
            ChangeMethod.Ocr => "Found by reading the screen (OCR): the new text is painted over the old one.",
            _ => "No text found under the crosshair. Type the text to look for.",
        };
        bool native = info.SuggestedMethod == ChangeMethod.Native;
        limitProcess.Text = $"Only in program \"{info.ProcessName}\"";
        limitProcess.Checked = info.ProcessName.Length > 0;
        limitTitle.Text = $"Only in windows titled \"{Trim(info.TopTitle, 50)}\"";
        limitTitle.Checked = native && !info.IsTop && info.TopTitle.Length > 0;
        limitTitle.Enabled = info.TopTitle.Length > 0;
        limitClass.Text = $"Only controls of class \"{info.ClassName}\"";
        limitClass.Checked = false;
        limitClass.Enabled = native;
        limitId.Text = $"Only control id {info.ControlId}";
        limitId.Checked = native && info.ControlId > 0 && !info.IsTop;
        limitId.Enabled = native && info.ControlId > 0 && !info.IsTop;
        alsoEnable.Checked = native && !info.Enabled;

        details.Items.Clear();
        foreach (var row in info.DetailRows()) details.Items.Add(new ListViewItem(row));

        ReadPosition();
        if (tabs.SelectedIndex > 2) tabs.SelectedIndex = 0;
    }

    // ---------------------------------------------------------------- text tab

    void BuildTextTab()
    {
        var page = new TabPage("Change text") { Padding = new Padding(10) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        int row = 0;
        void Row(string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Padding = new Padding(0, 6, 8, 0) }, 0, row);
            c.Margin = new Padding(3, 3, 3, 3);
            grid.Controls.Add(c, 1, row++);
        }
        Row("Text to find:", originalBox);
        Row("", foundByLabel);
        Row("New text:", newTextBox);

        foreach (TextAction a in Enum.GetValues<TextAction>())
            if (a != TextAction.None) actionBox.Items.Add(new Choice<TextAction>(a, Describe(a)));
        actionBox.SelectedIndex = 0;
        Row("Change:", Flow(actionBox));

        foreach (MatchMode m in Enum.GetValues<MatchMode>()) matchBox.Items.Add(m);
        matchBox.SelectedItem = MatchMode.Exact;
        Row("Match:", Flow(matchBox, ignoreCaseBox));

        methodBox.Items.Add(new Choice<ChangeMethod>(ChangeMethod.Auto, "Auto (best available)"));
        methodBox.Items.Add(new Choice<ChangeMethod>(ChangeMethod.Native, "Native — really change classic controls"));
        methodBox.Items.Add(new Choice<ChangeMethod>(ChangeMethod.Accessibility, "Accessibility — paint over (modern apps)"));
        methodBox.Items.Add(new Choice<ChangeMethod>(ChangeMethod.Ocr, "Screen reading (OCR) — paint over (anything)"));
        methodBox.SelectedIndex = 0;
        Row("Method:", Flow(methodBox));

        var limits = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        limitProcess.Text = "Only in this program";
        limitTitle.Text = "Only in windows with this title";
        limitClass.Text = "Only controls of this class";
        limitId.Text = "Only this control id";
        limits.Controls.AddRange(new Control[] { limitProcess, limitTitle, limitClass, limitId, alsoEnable });
        Row("Where:", limits);
        Row("", Flow(applyNowButton, saveRuleButton));
        grid.Controls.Add(new Label
        {
            AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(640, 0),
            Text = "Rules keep working while Customizer runs: when the program shows the text again (or opens the window later), it is changed again automatically.",
        }, 1, row++);

        applyNowButton.Click += (_, _) => CreateRuleFromForm(sessionOnly: true);
        saveRuleButton.Click += (_, _) => CreateRuleFromForm(sessionOnly: false);
        page.Controls.Add(grid);
        tabs.TabPages.Add(page);
    }

    static FlowLayoutPanel Flow(params Control[] cs)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        f.Controls.AddRange(cs);
        return f;
    }

    void SelectMethod(ChangeMethod m)
    {
        for (int i = 0; i < methodBox.Items.Count; i++)
            if (((Choice<ChangeMethod>)methodBox.Items[i]!).Value == m) methodBox.SelectedIndex = i;
    }

    void CreateRuleFromForm(bool sessionOnly)
    {
        var original = originalBox.Text;
        if (original.Length == 0 && pick == null)
        {
            MessageBox.Show(this, "Drag the crosshair onto something first, or type the text to find.", Text);
            return;
        }
        var action = ((Choice<TextAction>)actionBox.SelectedItem!).Value;
        var method = ((Choice<ChangeMethod>)methodBox.SelectedItem!).Value;
        var r = new Rule
        {
            Name = $"{Trim(original, 30)} → {Trim(newTextBox.Text, 30)}",
            OriginalText = original.Length > 0 ? original : null,
            NewText = newTextBox.Text,
            Action = action,
            TextMatch = (MatchMode)matchBox.SelectedItem!,
            IgnoreCase = ignoreCaseBox.Checked,
            Method = method,
            SessionOnly = sessionOnly,
            Commands = alsoEnable.Checked ? WindowCommand.Enable : WindowCommand.None,
        };
        if (pick != null)
        {
            if (limitProcess.Checked) r.ProcessName = pick.ProcessName;
            if (limitTitle.Checked && limitTitle.Enabled) r.WindowTitle = pick.TopTitle;
            if (limitClass.Checked && limitClass.Enabled) r.ClassName = pick.ClassName;
            if (limitId.Checked && limitId.Enabled) r.ControlId = pick.ControlId;
        }
        if (r.ProcessName == null && r.WindowTitle == null && r.Method is ChangeMethod.Ocr or ChangeMethod.Auto &&
            MessageBox.Show(this, "This rule applies to every program, and reading every window's text (OCR) is slow.\nContinue anyway?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        store.Add(r);
        AppendLog((sessionOnly ? "Applied for this session: " : "Saved rule: ") + r.Name);
        engine.Kick();
    }

    // ---------------------------------------------------------------- details tab

    void BuildDetailsTab()
    {
        var page = new TabPage("Details") { Padding = new Padding(6) };
        details.Columns.Add("Property", 160);
        details.Columns.Add("Value", 560);
        page.Controls.Add(details);
        tabs.TabPages.Add(page);
    }

    // ---------------------------------------------------------------- window tab

    IntPtr SelectedTarget()
    {
        if (pick == null || !Win32.IsWindow(pick.Hwnd))
        {
            MessageBox.Show(this, "No window selected. Drag the crosshair onto a window first.", Text);
            return IntPtr.Zero;
        }
        return targetTop.Checked ? pick.Top : pick.Hwnd;
    }

    void BuildWindowTab()
    {
        var page = new TabPage("Window") { Padding = new Padding(10) };
        var col = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        col.Controls.Add(Flow(new Label { Text = "Act on:", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }, targetControl, targetTop));

        var actions = new GroupBox { Text = "Actions", AutoSize = true, Padding = new Padding(8) };
        var af = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, MaximumSize = new Size(760, 0) };
        void Act(string text, Action<IntPtr> a)
        {
            var b = new Button { Text = text, AutoSize = true };
            b.Click += (_, _) => { var h = SelectedTarget(); if (h != IntPtr.Zero) { a(h); RefreshPickState(); } };
            af.Controls.Add(b);
        }
        Act("Enable", h => Win32.EnableWindow(h, true));
        Act("Disable", h => Win32.EnableWindow(h, false));
        Act("Show", h => Win32.ShowWindow(h, Win32.SW_SHOWNOACTIVATE));
        Act("Hide", h => Win32.ShowWindow(h, Win32.SW_HIDE));
        Act("Minimise", h => Win32.ShowWindow(h, Win32.SW_MINIMIZE));
        Act("Maximise", h => Win32.ShowWindow(h, Win32.SW_MAXIMIZE));
        Act("Restore", h => Win32.ShowWindow(h, Win32.SW_RESTORE));
        Act("Stay on top", h => Win32.SetWindowPos(h, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE));
        Act("Not on top", h => Win32.SetWindowPos(h, Win32.HWND_NOTOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE));
        Act("Click it", h => Win32.PostMessage(h, Win32.BM_CLICK, IntPtr.Zero, IntPtr.Zero));
        Act("Close", h => Win32.PostMessage(h, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero));
        actions.Controls.Add(af);
        col.Controls.Add(actions);

        var pos = new GroupBox { Text = "Size and position (pixels; controls are relative to their parent)", AutoSize = true, Padding = new Padding(8) };
        var read = new Button { Text = "Read", AutoSize = true };
        var apply = new Button { Text = "Apply", AutoSize = true };
        read.Click += (_, _) => ReadPosition();
        apply.Click += (_, _) =>
        {
            var h = SelectedTarget();
            if (h == IntPtr.Zero) return;
            Win32.MoveWindow(h, (int)posX.Value, (int)posY.Value, (int)posW.Value, (int)posH.Value, true);
        };
        pos.Controls.Add(Flow(new Label { Text = "X", AutoSize = true }, posX, new Label { Text = "Y", AutoSize = true }, posY,
            new Label { Text = "Width", AutoSize = true }, posW, new Label { Text = "Height", AutoSize = true }, posH, read, apply));
        col.Controls.Add(pos);

        var msg = new GroupBox { Text = "Send a Windows message (advanced)", AutoSize = true, Padding = new Padding(8) };
        msgBox.Items.AddRange(new object[] { "WM_CLOSE (0x0010)", "BM_CLICK (0x00F5)", "WM_SYSCOMMAND (0x0112)", "WM_COMMAND (0x0111)", "WM_ENABLE (0x000A)", "WM_SHOWWINDOW (0x0018)", "WM_NULL (0x0000)" });
        msgBox.SelectedIndex = 0;
        var send = new Button { Text = "Send", AutoSize = true };
        send.Click += (_, _) => SendUserMessage();
        msg.Controls.Add(Flow(new Label { Text = "Message", AutoSize = true }, msgBox, new Label { Text = "wParam", AutoSize = true }, wParamBox,
            new Label { Text = "lParam", AutoSize = true }, lParamBox, send, msgResult));
        col.Controls.Add(msg);

        targetControl.CheckedChanged += (_, _) => ReadPosition();
        page.Controls.Add(col);
        tabs.TabPages.Add(page);
    }

    void RefreshPickState()
    {
        if (pick == null) return;
        pick.Enabled = Win32.IsWindowEnabled(pick.Hwnd);
        pick.Visible = Win32.IsWindowVisible(pick.Hwnd);
        pick.Rect = Win.Rect(pick.Hwnd);
        details.Items.Clear();
        foreach (var row in pick.DetailRows()) details.Items.Add(new ListViewItem(row));
        ReadPosition();
    }

    void ReadPosition()
    {
        if (pick == null || !Win32.IsWindow(pick.Hwnd)) return;
        var h = targetTop.Checked ? pick.Top : pick.Hwnd;
        var r = Win.Rect(h);
        if (Win.IsChild(h))
        {
            var p = new POINT(r.X, r.Y);
            Win32.ScreenToClient(Win32.GetParent(h), ref p);
            r.Location = new Point(p.X, p.Y);
        }
        posX.Value = r.X; posY.Value = r.Y; posW.Value = r.Width; posH.Value = r.Height;
    }

    static bool TryParseNumber(string s, out long v)
    {
        s = s.Trim();
        var paren = s.IndexOf("(0x", StringComparison.OrdinalIgnoreCase);
        if (paren >= 0) s = s[(paren + 1)..].TrimEnd(')');
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(s[2..], NumberStyles.HexNumber, null, out v);
        return long.TryParse(s, out v);
    }

    void SendUserMessage()
    {
        var h = SelectedTarget();
        if (h == IntPtr.Zero) return;
        if (!TryParseNumber(msgBox.Text, out var m) || !TryParseNumber(wParamBox.Text, out var w) || !TryParseNumber(lParamBox.Text, out var l))
        {
            msgResult.Text = "Enter numbers (decimal or 0x hex).";
            return;
        }
        var ok = Win32.SendMessageTimeout(h, (int)m, (IntPtr)w, (IntPtr)l, Win32.SMTO_ABORTIFHUNG, 2000, out var result) != IntPtr.Zero;
        msgResult.Text = ok ? $"Result: {result.ToInt64()} (0x{result.ToInt64():X})" : "No answer (timed out or refused).";
    }

    // ---------------------------------------------------------------- rules tab

    void BuildRulesTab()
    {
        var page = new TabPage("Rules") { Padding = new Padding(6) };
        rulesList.Columns.Add("Name", 190);
        rulesList.Columns.Add("Program", 90);
        rulesList.Columns.Add("Find", 120);
        rulesList.Columns.Add("Change to", 120);
        rulesList.Columns.Add("Method", 90);
        rulesList.Columns.Add("Kept", 70);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        Button B(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += (_, _) => a(); buttons.Controls.Add(b); return b; }
        B("New…", () => EditRule(new Rule(), isNew: true));
        B("Edit…", EditSelectedRule);
        B("Duplicate", () => { foreach (var r in SelectedRules()) { var c = r.Clone(); c.Id = Guid.NewGuid().ToString("N"); c.Name += " (copy)"; c.SessionOnly = false; store.Add(c); } });
        B("Make permanent", () => { foreach (var r in SelectedRules()) { r.SessionOnly = false; store.Replace(r); } });
        B("Delete", DeleteSelectedRules);
        B("Restore original texts", () => { engine.RestoreAll(); AppendLog("Restoring original texts of changed controls."); });
        B("Import old Customiser files…", ImportLegacy);
        rulesList.DoubleClick += (_, _) => EditSelectedRule();
        rulesList.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) DeleteSelectedRules(); };
        rulesList.ItemChecked += (_, e) =>
        {
            if (fillingRules || e.Item.Tag is not string id) return;
            store.SetEnabled(id, e.Item.Checked);
        };
        page.Controls.Add(rulesList);
        page.Controls.Add(buttons);
        tabs.TabPages.Add(page);
    }

    List<Rule> SelectedRules()
    {
        var ids = rulesList.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag!).ToHashSet();
        return store.Snapshot().Where(r => ids.Contains(r.Id)).ToList();
    }

    void FillRules()
    {
        fillingRules = true;
        var selected = rulesList.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag!).ToHashSet();
        rulesList.BeginUpdate();
        rulesList.Items.Clear();
        foreach (var r in store.Snapshot())
        {
            var item = new ListViewItem(new[]
            {
                r.Name, r.ProcessName ?? "(any)", r.OriginalText ?? "", r.Action == TextAction.None ? "" : r.NewText ?? "",
                r.Method.ToString(), r.SessionOnly ? "Session" : "Saved",
            })
            { Tag = r.Id, Checked = r.Enabled, Selected = selected.Contains(r.Id) };
            if (r.SessionOnly) item.ForeColor = Color.DarkSlateBlue;
            rulesList.Items.Add(item);
        }
        rulesList.EndUpdate();
        fillingRules = false;
        UpdateStatus();
    }

    void EditSelectedRule()
    {
        var r = SelectedRules().FirstOrDefault();
        if (r != null) EditRule(r, isNew: false);
    }

    void EditRule(Rule rule, bool isNew)
    {
        using var dlg = new RuleEditorForm(rule.Clone());
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (isNew) store.Add(dlg.Rule); else store.Replace(dlg.Rule);
    }

    void DeleteSelectedRules()
    {
        var sel = SelectedRules();
        if (sel.Count == 0) return;
        if (MessageBox.Show(this, $"Delete {sel.Count} rule(s)? Texts they changed are put back.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        foreach (var r in sel) store.Remove(r.Id);
    }

    void ImportLegacy()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Choose MESSAGE.LST or EXCLUDE.LST from the old Customiser folder",
            Filter = "Customiser lists (*.lst)|*.lst|All files|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        int rules = 0, excl = 0;
        foreach (var file in dlg.FileNames)
        {
            try
            {
                if (Path.GetFileName(file).StartsWith("exclude", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var e in LegacyImporter.ImportExclusions(file))
                        if (!store.Settings.Exclusions.Contains(e, StringComparer.OrdinalIgnoreCase)) { store.Settings.Exclusions.Add(e); excl++; }
                }
                else
                {
                    foreach (var r in LegacyImporter.ImportMessages(file)) { store.Add(r); rules++; }
                }
            }
            catch (Exception ex) { MessageBox.Show(this, $"Could not read {file}:\n{ex.Message}", Text); }
        }
        store.Persist();
        FillSettings();
        MessageBox.Show(this, $"Imported {rules} rule(s) and {excl} exclusion(s).", Text);
    }

    // ---------------------------------------------------------------- settings tab

    void BuildSettingsTab()
    {
        var page = new TabPage("Settings & log") { Padding = new Padding(8) };
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var general = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        general.Controls.Add(startupBox);
        general.Controls.Add(closeToTrayBox);
        general.Controls.Add(Flow(new Label { Text = "Re-check windows every", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }, intervalBox, new Label { Text = "ms", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }));
        var openFolder = new Button { Text = "Open data folder", AutoSize = true };
        openFolder.Click += (_, _) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{store.DataDir}\"") { UseShellExecute = true });
        general.Controls.Add(openFolder);
        left.Controls.Add(general);
        left.Controls.Add(new Label { Text = "Never touch these programs or window classes (wildcards allowed):", AutoSize = true, Padding = new Padding(0, 10, 0, 2) });
        left.Controls.Add(exclusionList);
        var exButtons = new FlowLayoutPanel { AutoSize = true };
        var add = new Button { Text = "Add…", AutoSize = true };
        var addPicked = new Button { Text = "Add picked program", AutoSize = true };
        var remove = new Button { Text = "Remove", AutoSize = true };
        add.Click += (_, _) =>
        {
            var s = Prompt("Program name (e.g. notepad) or window class:");
            if (!string.IsNullOrWhiteSpace(s)) { store.Settings.Exclusions.Add(s.Trim()); store.Persist(); FillSettings(); }
        };
        addPicked.Click += (_, _) =>
        {
            if (pick == null || pick.ProcessName.Length == 0) return;
            store.Settings.Exclusions.Add(pick.ProcessName); store.Persist(); FillSettings();
        };
        remove.Click += (_, _) =>
        {
            if (exclusionList.SelectedItem is string s) { store.Settings.Exclusions.Remove(s); store.Persist(); FillSettings(); }
        };
        exButtons.Controls.AddRange(new Control[] { add, addPicked, remove });
        left.Controls.Add(exButtons);

        var right = new GroupBox { Text = "Activity", Dock = DockStyle.Fill };
        right.Controls.Add(logBox);
        split.Controls.Add(left, 0, 0);
        split.Controls.Add(right, 1, 0);
        page.Controls.Add(split);
        tabs.TabPages.Add(page);

        intervalBox.ValueChanged += (_, _) => { if (filling) return; store.Settings.ScanIntervalMs = (int)intervalBox.Value; store.Save(); };
        closeToTrayBox.CheckedChanged += (_, _) => { if (filling) return; store.Settings.CloseToTray = closeToTrayBox.Checked; store.Save(); };
        startupBox.CheckedChanged += (_, _) => { if (filling) return; SetStartup(startupBox.Checked); };
    }

    bool filling;

    void FillSettings()
    {
        filling = true;
        exclusionList.Items.Clear();
        foreach (var e in store.Settings.Exclusions) exclusionList.Items.Add(e);
        intervalBox.Value = Math.Clamp(store.Settings.ScanIntervalMs, (int)intervalBox.Minimum, (int)intervalBox.Maximum);
        closeToTrayBox.Checked = store.Settings.CloseToTray;
        startupBox.Checked = IsStartupEnabled();
        filling = false;
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static bool IsStartupEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("Customizer2") != null;
    }

    void SetStartup(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue("Customizer2", $"\"{Environment.ProcessPath}\" /tray");
            else k.DeleteValue("Customizer2", false);
        }
        catch (Exception ex) { MessageBox.Show(this, "Could not change the startup setting: " + ex.Message, Text); }
    }

    string? Prompt(string question)
    {
        using var f = new Form { Text = Text, AutoScaleDimensions = new SizeF(96F, 96F), AutoScaleMode = AutoScaleMode.Dpi, Font = Font, ClientSize = new Size(404, 110), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var box = new TextBox { Left = 12, Top = 36, Width = 380 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 236, Top = 70, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 317, Top = 70, Width = 75 };
        f.Controls.AddRange(new Control[] { new Label { Text = question, Left = 12, Top = 12, AutoSize = true }, box, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        return f.ShowDialog(this) == DialogResult.OK ? box.Text : null;
    }

    void AppendLog(string msg)
    {
        if (logBox.TextLength > 200_000) logBox.Text = logBox.Text[^100_000..];
        var line = $"{DateTime.Now:HH:mm:ss}  {msg}{Environment.NewLine}";
        logBox.AppendText(line);
        try
        {
            var path = Path.Combine(store.DataDir, "customizer.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd} {line}", System.Text.Encoding.UTF8);
        }
        catch { /* logging must never break the app */ }
    }

    // ---------------------------------------------------------------- tray, status, lifetime

    void BuildTray()
    {
        tray.Icon = AppIcon.Create(16);
        tray.Text = "Customizer 2.0";
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show Customizer", null, (_, _) => ShowFromTray());
        var toggle = new ToolStripMenuItem("Enabled") { CheckOnClick = true };
        toggle.CheckedChanged += (_, _) => enabledBox.Checked = toggle.Checked;
        menu.Items.Add(toggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        menu.Opening += (_, _) => toggle.Checked = enabledBox.Checked;
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowFromTray();
        tray.Visible = true;
    }

    void SetEngineEnabled(bool on)
    {
        engine.SetEnabled(on);
        if (!on) overlays.Clear();
        store.Settings.EngineEnabled = on;
        store.Save();
        tray.Icon = AppIcon.Create(16, on);
        UpdateStatus();
    }

    void UpdateStatus()
    {
        if (engine == null) return;
        var rules = store.Snapshot();
        statusLabel.Text = enabledBox.Checked
            ? $"{rules.Count(r => r.Enabled)} active rule(s)  ·  {overlays.Count} painted text patch(es)  ·  last check {engine.LastScanMs} ms"
            : "Customizer is disabled — no rules are applied.";
        tray.Text = Trim($"Customizer 2.0 — {(enabledBox.Checked ? "enabled" : "disabled")}", 63);
    }

    void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    void ExitApp()
    {
        reallyClose = true;
        Close();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == ShowMessage && ShowMessage != 0) { ShowFromTray(); return; }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!reallyClose && e.CloseReason == CloseReason.UserClosing && store.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            tray.ShowBalloonTip(2000, "Customizer 2.0", "Still running here. Right-click the icon to exit.", ToolTipIcon.Info);
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        watcher?.Dispose();
        overlays.Dispose();
        engine.Dispose();
        tray.Visible = false;
        tray.Dispose();
        frame.Dispose();
        base.OnFormClosed(e);
    }

    static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    void RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "/elevated") { UseShellExecute = true, Verb = "runas" });
            ExitApp();
        }
        catch (Win32Exception) { /* user said no */ }
    }

    static string Trim(string s, int max)
    {
        s = s.Replace("\r", " ").Replace("\n", " ");
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
