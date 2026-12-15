using Mobile.Common;

namespace ClassicStaffMaster;

// Delete a COMPANY row: says what goes with it; Delete stays greyed out until the company login is typed.
public sealed class DeleteCompanyDialog : Form
{
    public DeleteCompanyDialog(ControlRow r, int setupRows, Font font)
    {
        Text = "Delete company row"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; Font = font; Padding = new Padding(14, 12, 14, 12);

        var what = new Label
        {
            AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(0, 0, 0, 10),
            Text = $"{r.ClientName}, LOCA {r.Loca} / Unit {r.Unit ?? "-"}, login {r.UserId} (Id {r.CtrlId}, {(r.Active ? "ACTIVE" : "deactivated")})\n\n" +
                   "This is a company row, not a phone row. Deleted for good, and cannot be brought back:\n" +
                   "  - the company's login, password, API keys, API 2 address and validity\n" +
                   $"  - its own master setup rows in CLASSICNEW.MOBILE_MASTER_CONFIG: {setupRows}\n\n" +
                   "Activate phone can then no longer use this company; with New its details must be typed again. " +
                   "Phone rows already activated keep working."
        };
        var typed = new TextBox { Width = 260, CharacterCasing = CharacterCasing.Upper };
        var ask = new Label { AutoSize = true, Text = $"Type the login {r.UserId} to delete:" };
        var ok = new Button { Text = "Delete", Enabled = false, DialogResult = DialogResult.OK }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        Ui.Btn(ok); Ui.Btn(cancel);
        typed.TextChanged += (_, _) => ok.Enabled = string.Equals(typed.Text.Trim(), r.UserId.Trim(), StringComparison.OrdinalIgnoreCase);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
        bar.Controls.AddRange(new Control[] { cancel, ok });
        var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        foreach (var c in new Control[] { what, ask, typed, bar }) root.Controls.Add(c);
        Controls.Add(root); CancelButton = cancel; ActiveControl = typed;
    }
}
