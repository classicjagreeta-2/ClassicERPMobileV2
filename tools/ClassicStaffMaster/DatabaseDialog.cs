namespace ClassicStaffMaster;

// Choose database: CLASSICDEV or VSPLCLIENT (or another Oracle service typed in), user and password. The password is never saved.
public sealed class DatabaseDialog : Form
{
    public static readonly string[] Known = { "CLASSICDEV", "VSPLCLIENT" };

    readonly ComboBox _service = new() { DropDownStyle = ComboBoxStyle.DropDown, MaxLength = 60 };
    readonly TextBox _host = new() { MaxLength = 60 }, _user = new() { MaxLength = 30, CharacterCasing = CharacterCasing.Upper }, _pass = new() { UseSystemPasswordChar = true };
    readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 1521 };

    public string Host => _host.Text.Trim();
    public int Port => (int)_port.Value;
    public string Service => _service.Text.Trim();
    public string User => _user.Text.Trim();
    public string Password => _pass.Text;

    public DatabaseDialog(StaffSettings s, Font font)
    {
        Text = "Choose database"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; Font = font; Padding = new Padding(14, 12, 14, 12);

        _service.Items.AddRange(Known);
        _host.Text = s.Host; _service.Text = s.Service; _user.Text = s.User;
        if (int.TryParse(s.Port, out var p)) _port.Value = Math.Clamp(p, 1, 65535);

        var t = Ui.Grid(300);
        Ui.Put(t, "Database", _service); Ui.Put(t, "Host", _host); Ui.Put(t, "Port", _port); Ui.Put(t, "User", _user); Ui.Put(t, "Password", _pass);
        Ui.Put(t, "", new Label { Text = "Pick CLASSICDEV or VSPLCLIENT. The password is not saved.", AutoSize = true, ForeColor = SystemColors.GrayText });

        var ok = new Button { Text = "Connect" }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        Ui.Btn(ok); Ui.Btn(cancel);
        var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
        bar.Controls.AddRange(new Control[] { cancel, ok });
        var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        root.Controls.Add(t, 0, 0); root.Controls.Add(bar, 0, 1);
        Controls.Add(root); AcceptButton = ok; CancelButton = cancel;

        ok.Click += (_, _) =>
        {
            var why = Host == "" || Service == "" || User == "" ? "Fill in database, host and user." : Password == "" ? "Type the password." : null;
            if (why == null) { DialogResult = DialogResult.OK; return; }
            MessageBox.Show(this, why, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            ActiveControl = Password == "" && Service != "" ? _pass : _service;
        };
        Shown += (_, _) => ActiveControl = _pass;
    }
}
