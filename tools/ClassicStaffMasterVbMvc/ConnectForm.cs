using ClassicStaffMaster;

namespace ClassicStaffMasterVbMvc;

// Choose database: the saved databases (CLASSICDEV, VSPLCLIENT, ...) in a grid; pick one, type its password, Connect.
// Add / Remove / changing a field change the list, which is saved (without passwords) only when Connect is pressed.
public sealed class ConnectForm : Form
{
    readonly List<SavedDatabase> _list;
    readonly DataGridView _grid = new()
    {
        ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false, BackgroundColor = SystemColors.Window,
        BorderStyle = BorderStyle.FixedSingle, Width = 620, Height = 150, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
    };
    readonly TextBox _name = new() { MaxLength = 40 }, _host = new() { MaxLength = 60 }, _service = new() { MaxLength = 60 };
    readonly TextBox _user = new() { MaxLength = 30, CharacterCasing = CharacterCasing.Upper }, _pass = new() { UseSystemPasswordChar = true };
    readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 1521 };
    readonly Button _remove = new() { Text = "Remove" };
    bool _filling;

    public List<SavedDatabase> Databases => _list;
    public SavedDatabase Chosen => _list[_grid.CurrentRow!.Index];
    public string Password => _pass.Text;

    public ConnectForm(IEnumerable<SavedDatabase> saved, string? current, Font font)
    {
        _list = saved.Select(d => new SavedDatabase { Name = d.Name, Host = d.Host, Port = d.Port, Service = d.Service, User = d.User }).ToList();
        Text = "Choose database"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; Font = font; Padding = new Padding(14, 12, 14, 12);

        foreach (var h in new[] { "Name", "Host", "Port", "Service", "User" }) _grid.Columns.Add(h, h);
        _grid.Columns[2].FillWeight = 45;
        var slate = Color.FromArgb(60, 74, 102);   // #3c4a66, as the main list
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = slate, SelectionBackColor = slate, ForeColor = Color.White, SelectionForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold), Padding = new Padding(2, 4, 2, 4) };
        _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(246, 248, 251);
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(214, 228, 247); _grid.DefaultCellStyle.SelectionForeColor = Color.Black;

        var add = new Button { Text = "Add" };
        Ui.Btn(add); Ui.Btn(_remove);
        var listBar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 4, 0, 6) };
        listBar.Controls.AddRange(new Control[] { add, _remove });

        var t = Ui.Grid(460);
        Ui.Put(t, "Name", _name); Ui.Put(t, "Host", _host); Ui.Put(t, "Port", _port); Ui.Put(t, "Service name", _service);
        Ui.Put(t, "User", _user); Ui.Put(t, "Password", _pass);
        Ui.Put(t, "", new Label { Text = "The password is not saved.", AutoSize = true, ForeColor = SystemColors.GrayText });

        var ok = new Button { Text = "Connect" }; var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        Ui.Btn(ok); Ui.Btn(cancel);
        var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
        bar.Controls.AddRange(new Control[] { cancel, ok });

        var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        root.Controls.Add(_grid, 0, 0); root.Controls.Add(listBar, 0, 1); root.Controls.Add(t, 0, 2); root.Controls.Add(bar, 0, 3);
        Controls.Add(root); AcceptButton = ok; CancelButton = cancel;

        _grid.SelectionChanged += (_, _) => ShowChosen();
        foreach (var c in new Control[] { _name, _host, _port, _service, _user }) c.TextChanged += (_, _) => TakeFields();
        _port.ValueChanged += (_, _) => TakeFields();
        add.Click += (_, _) => { _list.Add(new SavedDatabase { Name = "NEW", Host = "103.234.116.64", Port = 1521, User = "CLASSICNEW" }); Fill(_list.Count - 1); ActiveControl = _name; _name.SelectAll(); };
        _remove.Click += (_, _) => Remove();
        ok.Click += (_, _) => Accept();

        Fill(Math.Max(0, _list.FindIndex(d => SavedDatabases.Same(d.Name, current))));
        Shown += (_, _) => ActiveControl = _pass;
    }

    void Fill(int select)
    {
        _filling = true;
        _grid.Rows.Clear();
        foreach (var d in _list) _grid.Rows.Add(d.Name, d.Host, d.Port, d.Service, d.User);
        _filling = false;
        if (_grid.Rows.Count > 0) { var i = Math.Clamp(select, 0, _grid.Rows.Count - 1); _grid.CurrentCell = _grid.Rows[i].Cells[0]; _grid.Rows[i].Selected = true; }
        ShowChosen();
    }

    void ShowChosen()
    {
        if (_filling) return;
        var has = _grid.CurrentRow != null;
        _remove.Enabled = has && _list.Count > 1;
        foreach (var c in new Control[] { _name, _host, _port, _service, _user }) c.Enabled = has;
        if (!has) return;
        var d = Chosen;
        _filling = true;
        _name.Text = d.Name; _host.Text = d.Host; _port.Value = Math.Clamp(d.Port, 1, 65535); _service.Text = d.Service; _user.Text = d.User; _pass.Text = "";
        _filling = false;
    }

    // a field changed: the chosen row and its grid line follow
    void TakeFields()
    {
        if (_filling || _grid.CurrentRow == null) return;
        var d = Chosen; var r = _grid.CurrentRow;
        d.Name = _name.Text.Trim(); d.Host = _host.Text.Trim(); d.Port = (int)_port.Value; d.Service = _service.Text.Trim(); d.User = _user.Text.Trim();
        r.Cells[0].Value = d.Name; r.Cells[1].Value = d.Host; r.Cells[2].Value = d.Port; r.Cells[3].Value = d.Service; r.Cells[4].Value = d.User;
    }

    void Remove()
    {
        if (_grid.CurrentRow == null || _list.Count < 2) return;
        var i = _grid.CurrentRow.Index;
        if (MessageBox.Show(this, $"Remove {_list[i].Name} from the list?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        _list.RemoveAt(i); Fill(i);
    }

    void Accept()
    {
        if (_grid.CurrentRow == null) return;
        var why = Chosen.Problem()
                  ?? (_list.Count(d => SavedDatabases.Same(d.Name, Chosen.Name)) > 1 ? "Another database in the list has this name." : null)
                  ?? (_pass.Text == "" ? "Type the password." : null);
        if (why == null) { DialogResult = DialogResult.OK; return; }
        MessageBox.Show(this, why, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        ActiveControl = _pass.Text == "" ? _pass : _name;
    }
}
