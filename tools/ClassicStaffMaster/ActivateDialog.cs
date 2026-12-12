using Mobile.Common;

namespace ClassicStaffMaster;

// Activate Phone: Phone ID + company (gives LOCA / UNIT, API 2 address and key) + validity. The row is inserted by the caller.
public sealed class ActivateDialog : Form
{
    readonly TextBox _phone = new() { PlaceholderText = "as shared from the phone, e.g. F2FF 51F2 157F 814D" };
    readonly Label _key = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    readonly ComboBox _company = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd-MMM-yyyy" };
    readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd-MMM-yyyy", ShowCheckBox = true };
    readonly List<ControlRow> _companies;

    public string PhoneId => _phone.Text.Trim();
    public ControlRow Company => _companies[_company.SelectedIndex];
    public DateTime ValidFrom => _from.Value.Date;
    public DateTime? ValidTo => _to.Checked ? _to.Value.Date : null;

    // from = the row selected in the list (optional): its Phone ID and company are filled in, and can be changed
    public ActivateDialog(List<ControlRow> companies, Font font, ControlRow? from = null)
    {
        _companies = companies;
        Text = "Activate phone"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; Font = font; Padding = new Padding(14, 12, 14, 12);

        foreach (var c in companies)
            _company.Items.Add($"{c.ClientName}  |  {c.Loca} / {c.Unit ?? "-"}  |  {c.IpAddress}:{c.HostedPort}  |  #{c.CtrlId}");
        if (_company.Items.Count > 0) _company.SelectedIndex = 0;

        var t = Ui.Grid(520);
        Ui.Put(t, "Phone ID", _phone);
        Ui.Put(t, "", _key);
        Ui.Put(t, "Company", _company);
        Ui.Put(t, "Valid from", _from);
        Ui.Put(t, "Valid to", _to);
        Ui.Put(t, "Activated by", new Label { Text = MainForm.ActivatedBy, AutoSize = true });

        var ok = new Button { Text = "Activate" }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        Ui.Btn(ok); Ui.Btn(cancel);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
        bar.Controls.AddRange(new Control[] { cancel, ok });
        var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        root.Controls.Add(t, 0, 0); root.Controls.Add(bar, 0, 1);
        Controls.Add(root);
        AcceptButton = ok; CancelButton = cancel;

        _phone.TextChanged += (_, _) => _key.Text = PhoneId.Length == 0 ? "" : "Stored as " + PhoneIds.Key(PhoneId);
        _company.SelectedIndexChanged += (_, _) => Defaults();
        if (from != null)
        {
            _phone.Text = from.PhoneId ?? "";
            // pre-filled from the list = that phone: the Phone ID cannot be changed (a new phone: no row selected)
            if (!string.IsNullOrWhiteSpace(from.PhoneId)) { _phone.ReadOnly = true; _phone.TabStop = false; }
            // a company row itself, otherwise the company row of the same client / LOCA / UNIT
            var i = companies.FindIndex(c => c.CtrlId == from.CtrlId);
            if (i < 0) i = companies.FindIndex(c => c.ClientName == from.ClientName && c.Loca == from.Loca && c.Unit == from.Unit);
            if (i >= 0) _company.SelectedIndex = i;
        }
        Defaults();
        ok.Click += (_, _) => { if (Valid()) DialogResult = DialogResult.OK; };
    }

    // validity starts from the company's own dates
    void Defaults()
    {
        if (_company.SelectedIndex < 0) return;
        var c = Company;
        _from.Value = c.ActiveDate is { } a && a.Date > DateTime.Today ? a.Date : DateTime.Today;
        if (c.Validity is { } v) { _to.Value = v.Date; _to.Checked = true; } else _to.Checked = false;
    }

    bool Valid()
    {
        string? why = null;
        if (PhoneIds.Key(PhoneId).Length < 6) why = "The Phone ID needs at least 6 letters or digits.";
        else if (_company.SelectedIndex < 0) why = "Choose the company.";
        else if (ValidTo is { } to && to < ValidFrom) why = "Valid to is before Valid from.";
        else if (Company.Validity is { } cv && (ValidTo == null || ValidTo > cv.Date)) why = $"The company is valid only until {cv:dd-MMM-yyyy}; the phone cannot go beyond it.";
        if (why == null) return true;
        MessageBox.Show(this, why, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }
}
