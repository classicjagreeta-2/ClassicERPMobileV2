using Mobile.Common;

namespace MobileKeyManager;

// Lets the admin type their OWN login password and / or API key for a company (instead of a generated one).
// Only the hashes are stored by the caller; a field left blank keeps the value that is saved now.
public sealed class SetSecretDialog : Form
{
    readonly TextBox _pw = new() { UseSystemPasswordChar = true }, _pw2 = new() { UseSystemPasswordChar = true };
    readonly TextBox _key = new() { Font = new Font("Consolas", 10.5f) };
    readonly CheckBox _show = new() { Text = "Show password", AutoSize = true };

    public string? NewPassword { get; private set; }
    public string? NewApiKey { get; private set; }

    public SetSecretDialog(string company, string login)
    {
        Text = $"Set password / API key - {company}";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16, 12, 16, 12);

        var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 380));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        int row = 0;
        void Span(Control c) { t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.Controls.Add(c, 0, row); t.SetColumnSpan(c, 3); row++; }
        void Put(string label, Control c, Control? extra = null)
        {
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 10, 8) }, 0, row);
            c.Dock = DockStyle.Fill; c.Margin = new Padding(0, 4, 8, 4); t.Controls.Add(c, 1, row);
            if (extra != null) t.Controls.Add(extra, 2, row);
            row++;
        }

        Span(new Label { Text = $"Company: {company}     Login: {login}", AutoSize = true, Margin = new Padding(0, 0, 0, 8) });
        Put("New password", _pw);
        Put("Repeat password", _pw2, _show);
        var gen = new Button { Text = "Generate", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 3, 0, 3) };
        Put("New API key", _key, gen);
        Span(new Label
        {
            Text = "Leave a field blank to keep what is saved now. Only a hash is stored (never the text you type), so the app signs in with exactly " +
                   "these values. The old value stops working when you save.\n" +
                   "Password: at least 6 characters.  API key: at least 16 characters, letters / digits / - _ . only.",
            ForeColor = SystemColors.GrayText, AutoSize = true, MaximumSize = new Size(620, 0), Margin = new Padding(0, 6, 0, 8)
        });

        var ok = new Button { Text = "Save", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 4, 14, 4), Margin = new Padding(8, 4, 0, 4) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 4, 14, 4), Margin = new Padding(8, 4, 0, 4), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        Span(buttons);
        Controls.Add(t);
        AcceptButton = ok; CancelButton = cancel;

        _show.CheckedChanged += (_, _) => { _pw.UseSystemPasswordChar = _pw2.UseSystemPasswordChar = !_show.Checked; };
        gen.Click += (_, _) => _key.Text = Hashing.NewApiKey();
        ok.Click += (_, _) =>
        {
            var pw = _pw.Text; var key = _key.Text.Trim();
            if (pw == "" && key == "") { MessageBox.Show(this, "Type a new password, a new API key, or both.", Text); return; }
            if (pw != "")
            {
                if (pw != _pw2.Text) { MessageBox.Show(this, "The two passwords are not the same.", Text); return; }
                if (pw.Length < 6 || pw.Length > 200) { MessageBox.Show(this, "The password must be 6 to 200 characters.", Text); return; }
                if (pw.Any(char.IsControl) || pw != pw.Trim()) { MessageBox.Show(this, "The password may not start or end with a space or contain control characters.", Text); return; }
            }
            if (key != "" && !System.Text.RegularExpressions.Regex.IsMatch(key, @"^[A-Za-z0-9\-_.]{16,100}$"))
            { MessageBox.Show(this, "The API key must be 16 to 100 characters: letters, digits and - _ . only.", Text); return; }
            NewPassword = pw == "" ? null : pw;
            NewApiKey = key == "" ? null : key;
            DialogResult = DialogResult.OK;
        };
    }
}
