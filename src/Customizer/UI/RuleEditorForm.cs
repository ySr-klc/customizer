using System.Drawing;
using System.Windows.Forms;
using Customizer.Core;

namespace Customizer.UI;

/// <summary>Edits every field of a rule in a property grid.</summary>
sealed class RuleEditorForm : Form
{
    public Rule Rule { get; }

    public RuleEditorForm(Rule rule)
    {
        Rule = rule;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Edit rule";
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(540, 580);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        var grid = new PropertyGrid { Dock = DockStyle.Fill, SelectedObject = rule, ToolbarVisible = false, PropertySort = PropertySort.Categorized, HelpVisible = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(6) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(grid);
        Controls.Add(buttons);
        ResumeLayout(false);
        PerformLayout();
    }
}
