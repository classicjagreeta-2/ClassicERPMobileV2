using ClassicStaffMaster;
using Mobile.Common;

namespace ClassicStaffMasterVbMvc;

// New / Edit of one phone row, with the Technology (VB / MVC) chosen by name instead of by leaving the Unit blank.
public sealed class PhoneForm : Form
{
    readonly ComboBox _copy = new() { DropDownStyle = ComboBoxStyle.DropDownList }, _tech = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox _phone = new() { MaxLength = 60, PlaceholderText = "e.g. F2FF 51F2 157F 814D" }, _name = new() { MaxLength = 100 };
    readonly TextBox _loca = Upper(10), _unit = Upper(20), _main = Upper(10), _schema = Upper(30);
    readonly TextBox _doc = new() { MaxLength = 10, PlaceholderText = "blank = year in the schema name" }, _ip = new() { MaxLength = 60 }, _db = new() { MaxLength = 60 };
    readonly TextBox _key = new() { MaxLength = 100, UseSystemPasswordChar = true, PlaceholderText = "DataApi__ApiKey of that API 2 (16+)" };
    readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 94 }, _dbPort = new() { Minimum = 1, Maximum = 65535, Value = 1521 };
    readonly NumericUpDown _minutes = new() { Minimum = 0, Maximum = 44640 };
    readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd-MMM-yyyy", ShowCheckBox = true };
    readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd-MMM-yyyy", ShowCheckBox = true };
    readonly CheckBox _active = new() { Text = "Active", AutoSize = true, Checked = true };
    readonly Label _techInfo = new() { AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText };
    readonly ControlRow? _edit;
    readonly string? _fileKey;   // the API 2 key of the connected database's start file (LAB_ / PRODUCT_), null = none
    string _lastUnit = "";   // the Unit typed before VB was chosen, given back when MVC is chosen again

    public ControlRow Result { get; private set; } = new();

    static TextBox Upper(int max) => new() { MaxLength = max, CharacterCasing = CharacterCasing.Upper };
    AppMode? Chosen => _tech.SelectedIndex switch { 0 => AppMode.VB, 1 => AppMode.MVC, _ => null };

    public PhoneForm(IEnumerable<ControlRow> rows, Font font, SavedDatabase? db, ControlRow? edit = null)
    {
        _edit = edit;
        var (fileKey, keyNote) = Api2KeyFile.Read(db);
        _fileKey = fileKey;
        var list = rows.OrderBy(r => r.ClientName).ThenBy(r => r.CtrlId).ToList();
        Text = edit == null ? "New phone" : $"Edit phone - Id {edit.CtrlId}"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; Font = font; Padding = new Padding(14, 12, 14, 12);

        _tech.Items.AddRange(new object[] { "VB", "MVC" });
        _copy.Items.Add("(none - type the details)");
        foreach (var r in list)
            _copy.Items.Add($"{r.ClientName}  |  {r.Mode}  |  {r.Loca} / {r.Unit ?? "-"}  |  #{r.CtrlId}{(r.Active ? "" : "  (deactivated)")}");
        _copy.SelectedIndex = 0;
        _from.Value = DateTime.Today; _to.Value = new DateTime(DateTime.Today.Year, 12, 31);

        var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 4 };
        foreach (var w in new[] { 0, 250, 0, 250 }) t.ColumnStyles.Add(w == 0 ? new ColumnStyle(SizeType.AutoSize) : new ColumnStyle(SizeType.Absolute, w));
        var row = 0;
        void Put(string l1, Control c1, string? l2 = null, Control? c2 = null)
        {
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label L(string s) => new() { Text = s, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 10, 8) };
            t.Controls.Add(L(l1), 0, row); c1.Dock = DockStyle.Fill; c1.Margin = new Padding(0, 4, c2 == null ? 0 : 18, 4); t.Controls.Add(c1, 1, row);
            if (c2 == null) t.SetColumnSpan(c1, 3);
            else { t.Controls.Add(L(l2!), 2, row); c2.Dock = DockStyle.Fill; c2.Margin = new Padding(0, 4, 0, 4); t.Controls.Add(c2, 3, row); }
            row++;
        }
        if (edit == null) Put("Copy details from", _copy);
        Put("Technology *", _tech, "Status", _active);
        Put("", _techInfo);
        Put("Phone ID *", _phone, "Company name *", _name);
        Put("LOCA *", _loca, "Unit (MVC) *", _unit);
        Put("Main unit (VB)", _main, "Doc year", _doc);
        Put("API 2 address *", _ip, "API 2 port *", _port);
        Put("API 2 key *", _key, "Token minutes", _minutes);
        Put("Database *", _db, "Database port *", _dbPort);
        if (_fileKey != null && edit != null && !string.IsNullOrEmpty(edit.Api2Key) && edit.Api2Key != _fileKey)
            keyNote += " The row had a different key: Save replaces it.";
        Put("", new Label { Text = keyNote, AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText });
        Put("Schema *", _schema, "Activated by", new Label { Text = MainForm.ActivatedBy, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft });
        Put("Valid from", _from, "Valid to", _to);
        var hint = new Label { AutoSize = true, MaximumSize = new Size(700, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(0, 6, 0, 0),
            Text = "* required.  Database = Oracle service name.  Token minutes 0 = the maximum of API 1." };
        t.Controls.Add(hint, 0, row); t.SetColumnSpan(hint, 4);

        _active.Enabled = edit != null;   // a new phone is always active
        _tech.SelectedIndexChanged += (_, _) => ShowTechnology();
        ShowTechnology();
        if (edit != null)
        {
            CopyFrom(edit);
            _phone.Text = edit.PhoneId ?? ""; _phone.ReadOnly = true; _phone.TabStop = false;
            _active.Checked = edit.Active;
            // the row's own dates, also when they have passed; unticked = no date
            if (edit.ActiveDate is { } a) { _from.Value = a.Date; _from.Checked = true; } else _from.Checked = false;
            if (edit.Validity is { } v) { _to.Value = v.Date; _to.Checked = true; } else _to.Checked = false;
        }

        if (_fileKey != null) _key.Text = _fileKey;

        var ok = new Button { Text = "Save" }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        Ui.Btn(ok); Ui.Btn(cancel);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
        bar.Controls.AddRange(new Control[] { cancel, ok });
        var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        root.Controls.Add(t, 0, 0); root.Controls.Add(bar, 0, 1);
        Controls.Add(root); AcceptButton = ok; CancelButton = cancel; ActiveControl = _tech;

        _copy.SelectedIndexChanged += (_, _) => { if (_copy.SelectedIndex > 0) CopyFrom(list[_copy.SelectedIndex - 1]); };
        ok.Click += (_, _) => Accept();
    }

    void ShowTechnology()
    {
        if (Chosen == AppMode.MVC) { if (_unit.Text == "") _unit.Text = _lastUnit; }
        else if (_unit.Text != "") { _lastUnit = _unit.Text; _unit.Text = ""; }
        _unit.Enabled = Chosen == AppMode.MVC;
        _main.Enabled = Chosen == AppMode.VB;
        _techInfo.Text = Chosen switch
        {
            AppMode.VB => "VB: divisions of this LOCA. API 2 finds the schema through WAGES_CONTROL and MASTER_TABLE_LOCATION where that is set up.",
            AppMode.MVC => "MVC: divisions of this LOCA and Unit, read from the schema below.",
            _ => "Choose VB or MVC first."
        };
    }

    // everything except the Phone ID; an end date that has passed is not copied
    void CopyFrom(ControlRow r)
    {
        _unit.Text = ""; _lastUnit = r.Unit ?? ""; _tech.SelectedIndex = r.Mode == AppMode.VB ? 0 : 1; ShowTechnology();
        _name.Text = r.ClientName; _loca.Text = r.Loca ?? ""; _main.Text = r.MainUnit ?? ""; _doc.Text = r.DocYear ?? "";
        _ip.Text = r.IpAddress; _port.Value = Math.Clamp(r.HostedPort, 1, 65535); _key.Text = _fileKey ?? r.Api2Key ?? ""; _minutes.Value = Math.Clamp(r.TokenMinutes, 0, 44640);
        _db.Text = r.DatabaseName; _dbPort.Value = Math.Clamp(r.DatabasePort, 1, 65535); _schema.Text = r.SchemaName;
        if (r.Validity is { } v && v.Date >= DateTime.Today) { _to.Value = v.Date; _to.Checked = true; }
    }

    void Accept()
    {
        var r = new ControlRow
        {
            CtrlId = _edit?.CtrlId ?? 0, PhoneId = _phone.Text.Trim(), ClientName = _name.Text.Trim(), Loca = _loca.Text.Trim(), Unit = _unit.Text.Trim(), MainUnit = _main.Text.Trim(), DocYear = _doc.Text.Trim(),
            IpAddress = _ip.Text.Trim(), HostedPort = (int)_port.Value, Api2Key = _key.Text.Trim(), TokenMinutes = (int)_minutes.Value,
            DatabaseName = _db.Text.Trim(), DatabasePort = (int)_dbPort.Value, SchemaName = _schema.Text.Trim(), Active = _edit == null || _active.Checked,
            ActiveDate = _from.Checked ? _from.Value.Date : null, Validity = _to.Checked ? _to.Value.Date : null,
        };
        var why = Technology.Apply(r, Chosen);
        var (errors, warnings) = ControlValidator.Validate(r, phoneRow: true);
        if (why != null) errors.Insert(0, why);
        if (string.IsNullOrWhiteSpace(r.Loca) && !errors.Any(x => x.StartsWith("LOCA"))) errors.Add("LOCA is required: API 2 reads the masters by LOCA.");
        if (errors.Count > 0) { MessageBox.Show(this, string.Join("\n", errors.Select(x => "- " + x)), "Please correct", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (_edit is { } e && !(Same(e.Loca, r.Loca) && Same(e.Unit, r.Unit) && Same(e.SchemaName, r.SchemaName)))
            warnings.Add("The Technology, LOCA, Unit or Schema changed, but the phone's machine stays at the old place. If it is registered: answer No, use Register at client > Remove phone, then change it here and register again.");
        if (warnings.Count > 0 && MessageBox.Show(this, string.Join("\n", warnings.Select(x => "- " + x)) + "\n\nSave anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Result = r; DialogResult = DialogResult.OK;
    }

    static bool Same(string? a, string? b) => (a ?? "").Trim().Equals((b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
}
