using ClassicStaffMaster;
using Mobile.Common;

namespace ClassicStaffMasterVbMvc;

// Classic Staff Master (VB / MVC): runs beside the first Classic Staff Master, on the same MOBILE_CONTROL phone rows.
// What is different: the Technology (VB / MVC) is chosen by name, and registering at the client asks for the ERP user only when that client
// needs it and finds the machine by itself. No table, API 1 or API 2 change: UNIT still says VB (blank) or MVC (filled).
// Company rows are not listed or changed here (first Classic Staff Master / MobileKeyManager).
public sealed class MainForm : Form
{
    public const string ActivatedBy = "CLASSIC";   // the same value as the first Classic Staff Master

    readonly Settings _s = Settings.Load();
    ControlRepository? _repo;
    List<ControlRow> _all = new();

    SavedDatabase? _db;   // the database connected to now
    public bool ChooseDatabaseAtStart { get; set; } = true;
    readonly Label _dbName = new() { AutoSize = true, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Margin = new Padding(6, 9, 6, 0), Text = "Not connected" };
    readonly Label _dbInfo = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 10, 12, 0) };
    readonly TextBox _filter = new() { PlaceholderText = "type to filter by Phone ID, company, LOCA or unit" };
    readonly ComboBox _techFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox _showInactive = new() { Text = "Show deactivated", AutoSize = true, Checked = true };
    readonly Button _connect = new() { Text = "Choose database..." }, _refresh = new() { Text = "Refresh", Enabled = false };
    readonly ToolStripButton _close = Ui.Tool("Close", 0xE711, enabled: true);
    readonly ToolStripButton _new = Ui.Tool("New", 0xE710);
    readonly ToolStripButton _edit = Ui.Tool("Edit", 0xE70F);
    readonly ToolStripButton _delete = Ui.Tool("Delete", 0xE74D);
    readonly ToolStripButton _client = Ui.Tool("Register at client", 0xE77B);
    readonly ToolStripButton _deactivate = Ui.Tool("Deactivate", 0xE71A);
    readonly ToolStripButton _enable = Ui.Tool("Re-enable", 0xE768);
    readonly ToolStripButton _reissue = Ui.Tool("Re-issue activation", 0xE72C);
    readonly ToolStripLabel _mode = new("VIEW") { Alignment = ToolStripItemAlignment.Right, BackColor = Color.FromArgb(60, 74, 102), ForeColor = Color.White, Margin = new Padding(6, 8, 6, 8), Padding = new Padding(8, 0, 8, 0) };
    readonly ToolStrip _bar = new() { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, ShowItemToolTips = true, Padding = new Padding(4, 2, 4, 2) };
    readonly Label _showing = new() { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8, 5, 8, 5), Text = "Showing 0" };
    readonly DataGridView _grid = new()
    {
        ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false, AutoGenerateColumns = false,
        BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
    };
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Not connected." };

    public MainForm()
    {
        Text = "Classic Staff Master (VB / MVC)";
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f); StartPosition = FormStartPosition.CenterScreen; MinimumSize = new Size(1000, 560); Size = new Size(1250, 700);

        // the database in use, and the button that opens the Choose database window (also opened by itself at start)
        var db = new GroupBox { Text = "Database (MOBILE_CONTROL)", Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 8) };
        var dbFlow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
        Ui.Btn(_connect);
        dbFlow.Controls.AddRange(new Control[] { _dbName, _dbInfo, _connect });
        db.Controls.Add(dbFlow);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(4) };
        _techFilter.Items.AddRange(new object[] { "VB and MVC", "VB only", "MVC only" }); _techFilter.SelectedIndex = 0;
        _filter.Width = 400; _filter.Margin = new Padding(4, 4, 8, 4); _techFilter.Width = 150; _techFilter.Margin = new Padding(4, 4, 8, 4); _showInactive.Margin = new Padding(4, 7, 8, 4); Ui.Btn(_refresh);
        top.Controls.AddRange(new Control[] { _filter, _techFilter, _showInactive, _refresh });

        foreach (var h in new[] { "Id", "Phone ID", "Company", "Technology", "LOCA", "Unit", "Schema", "Status", "Valid from", "Valid to", "Activated on", "Activated by", "Key collected", "Last renewed" })
        {
            var c = new DataGridViewTextBoxColumn { HeaderText = h };
            if (h == "Company") { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = 180; }
            _grid.Columns.Add(c);
        }
        var slate = Color.FromArgb(60, 74, 102);   // #3c4a66
        _grid.DefaultCellStyle.Padding = new Padding(2); _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = slate, SelectionBackColor = slate, ForeColor = Color.White, SelectionForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold), Padding = new Padding(2, 4, 2, 4) };
        _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(246, 248, 251);
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(214, 228, 247); _grid.DefaultCellStyle.SelectionForeColor = Color.Black;
        _grid.GridColor = Color.FromArgb(214, 219, 227);

        _bar.Renderer = new ToolbarRenderer { Danger = _delete };
        foreach (var b in new[] { _close, _new, _edit, _delete, _client, _deactivate, _enable, _reissue })
        {
            b.Image = Ui.Glyph((int)b.Tag!, LogicalToDeviceUnits(16), b == _delete ? Color.FromArgb(185, 28, 28) : slate);
            _bar.Items.Add(b); _bar.Items.Add(new ToolStripSeparator());
        }
        _bar.Items.Add(_mode);
        var title = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Padding = new Padding(8, 6, 8, 4) };
        var icon = new PictureBox { Size = new Size(38, 38), SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Color.FromArgb(225, 234, 248), Image = Ui.Glyph(0xE8EA, LogicalToDeviceUnits(22), slate) };
        title.Controls.Add(icon, 0, 0); title.SetRowSpan(icon, 2);
        title.Controls.Add(new Label { Text = "Classic Staff Master (VB / MVC)", AutoSize = true, Font = new Font(Font.FontFamily, 12f, FontStyle.Bold), Margin = new Padding(6, 0, 0, 0) }, 1, 0);
        title.Controls.Add(new Label { Text = "Activate phones by technology (MOBILE_CONTROL)", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(6, 0, 0, 0) }, 1, 1);
        var strip = new StatusStrip { SizingGrip = false }; strip.Items.Add(_status);
        Controls.Add(_grid); Controls.Add(_showing); Controls.Add(top); Controls.Add(db); Controls.Add(title); Controls.Add(_bar); Controls.Add(strip);

        _connect.Click += async (_, _) => await ConnectAsync();
        Shown += async (_, _) => { if (ChooseDatabaseAtStart) await ConnectAsync(); };
        _refresh.Click += async (_, _) => await LoadAsync();
        _filter.TextChanged += (_, _) => Fill();
        _techFilter.SelectedIndexChanged += (_, _) => Fill();
        _showInactive.CheckedChanged += (_, _) => Fill();
        _grid.SelectionChanged += (_, _) => UpdateButtons();
        _close.Click += (_, _) => Close();
        _new.Click += async (_, _) => await NewAsync();
        _edit.Click += async (_, _) => await EditAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _client.Click += (_, _) => { if (Selected() is { } r) Register(r); };
        _deactivate.Click += async (_, _) => await SetStatusAsync(false);
        _enable.Click += async (_, _) => await SetStatusAsync(true);
        _reissue.Click += async (_, _) => await ReissueAsync();
    }

    void Info(string text) => MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    void Warn(string text) => MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    bool Ask(string text) => MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    // ---------------------------------------------------------------- connection / list
    // Choose database: CLASSICDEV, VSPLCLIENT or any other saved one. Cancel keeps the database in use (if any).
    async Task ConnectAsync()
    {
        using var dlg = new ConnectForm(_s.Databases, _db?.Name ?? _s.LastDatabase, Font);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var d = dlg.Chosen;
        _s.Databases = dlg.Databases; _s.LastDatabase = d.Name; _s.Save();   // the list and the choice, never the password
        _repo = null; _db = null; ShowRows(new()); ShowDatabase();             // nothing of the previous database stays on screen
        _repo = new ControlRepository(RegisterForm.ConnectionString(d.Host.Trim(), d.Port, d.Service.Trim(), d.User.Trim(), dlg.Password));
        _db = d;
        await LoadAsync();
    }

    void ShowDatabase()
    {
        _dbName.Text = _db == null ? "Not connected" : _db.Name;
        _dbInfo.Text = _db?.ToString() ?? "";
        Text = "Classic Staff Master (VB / MVC)" + (_db == null ? "" : " - " + _db.Name);
    }

    async Task LoadAsync(long? select = null)
    {
        if (_repo == null) return;
        try
        {
            UseWaitCursor = true; _status.Text = "Reading MOBILE_CONTROL...";
            ShowRows(await _repo.ListAll(), select);
            _refresh.Enabled = true;
            var phones = _all.Where(r => r.IsPhoneRow).ToList();
            ShowDatabase();
            _status.Text = $"Connected to {_db?.Name} - {phones.Count} phone(s): {phones.Count(r => r.Mode == AppMode.VB)} VB, {phones.Count(r => r.Mode == AppMode.MVC)} MVC.";
        }
        catch (Exception ex)
        {
            var name = _db?.Name;
            _repo = null; _db = null; _refresh.Enabled = false; ShowRows(new()); ShowDatabase();
            _status.Text = "Not connected.";
            Warn($"Could not read MOBILE_CONTROL in {name}:\n" + Ui.FirstLine(ex.Message));
        }
        finally { UseWaitCursor = false; }
    }

    public void ShowRows(List<ControlRow> rows, long? select = null) { _all = rows; Fill(select); }

    void Fill(long? select = null)
    {
        var keep = select ?? Selected()?.CtrlId;
        var f = _filter.Text.Trim();
        _grid.Rows.Clear();
        foreach (var r in _all.Where(r => r.IsPhoneRow && (r.Active || _showInactive.Checked))
                     .Where(r => _techFilter.SelectedIndex <= 0 || r.Mode == (_techFilter.SelectedIndex == 1 ? AppMode.VB : AppMode.MVC))
                     .Where(r => f == "" || $"{r.PhoneId} {r.PhoneKey} {r.ClientName} {r.Loca} {r.Unit}".Contains(f, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(r => r.ClientName).ThenByDescending(r => r.ActivatedOn))
        {
            var i = _grid.Rows.Add(r.CtrlId, r.PhoneId, r.ClientName, r.Mode.ToString(), r.Loca, r.Unit ?? "-", r.SchemaName, r.Active ? "Active" : "Deactivated",
                r.ActiveDate?.ToString("dd-MMM-yyyy") ?? "", r.Validity?.ToString("dd-MMM-yyyy") ?? "", r.ActivatedOn?.ToString("dd-MMM-yyyy HH:mm") ?? "", r.ActivatedBy ?? "",
                r.SecretHash == null ? "No" : "Yes", r.LastRenewed?.ToString("dd-MMM-yyyy HH:mm") ?? "");
            _grid.Rows[i].Tag = r;
            if (!r.Active) _grid.Rows[i].DefaultCellStyle.ForeColor = SystemColors.GrayText;
        }
        _grid.ClearSelection();
        foreach (DataGridViewRow g in _grid.Rows) if (keep != null && (g.Tag as ControlRow)?.CtrlId == keep) g.Selected = true;
        _showing.Text = $"Showing {_grid.Rows.Count}";
        UpdateButtons();
    }

    ControlRow? Selected() => _grid.SelectedRows.Count == 1 ? _grid.SelectedRows[0].Tag as ControlRow : null;

    void UpdateButtons()
    {
        var r = _repo == null ? null : Selected();
        _new.Enabled = _repo != null;
        _edit.Enabled = _delete.Enabled = _client.Enabled = r != null;
        _deactivate.Enabled = r is { Active: true };
        _enable.Enabled = r is { Active: false };
        _reissue.Enabled = r is { Active: true, SecretHash: not null };
    }

    // ---------------------------------------------------------------- actions
    ControlRow? OpenForm(string mode, ControlRow? row)
    {
        using var dlg = new PhoneForm(_all, Font, row);
        _mode.Text = mode;
        try { return dlg.ShowDialog(this) == DialogResult.OK ? dlg.Result : null; }
        finally { _mode.Text = "VIEW"; }
    }

    void Register(ControlRow r) { using var d = new RegisterForm(r, Font, _db); d.ShowDialog(this); }

    // one change of MOBILE_CONTROL, then the list is read again. The change returns the row to select; null = the row was not there any more.
    async Task<bool> Run(string what, Func<ControlRepository, Task<long?>> change)
    {
        if (_repo == null) return false;
        long? id;
        try { id = await change(_repo); }
        catch (Exception ex) when (ControlRepository.IsDuplicateLogin(ex)) { Warn("Nothing was changed: another active row already has this phone. Deactivate it first."); return false; }
        catch (Exception ex) { Warn($"{what} failed (nothing was changed):\n" + Ui.FirstLine(ex.Message)); return false; }
        await LoadAsync(id);
        if (id == null) Warn("Nothing was changed: the row no longer exists. The list has been refreshed.");
        return id != null;
    }

    async Task NewAsync()
    {
        if (OpenForm("NEW", null) is not { } row) return;
        long id = 0;
        if (!await Run("Saving the phone", async repo => id = await repo.InsertPhoneRow(row, ActivatedBy))) return;
        if (_all.FirstOrDefault(r => r.CtrlId == id) is { } saved &&
            MessageBox.Show(this, $"Phone {saved.PhoneKey} is saved as {saved.Mode} for {saved.ClientName} (Id {id}).\n\nIt can log in only after it is registered at the client. Register it now?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Register(saved);
    }

    async Task EditAsync()
    {
        if (Selected() is not { } r || OpenForm("EDIT", r) is not { } row) return;
        if (await Run("Saving the phone", async repo => await repo.UpdatePhoneRow(row) ? r.CtrlId : null))
            Info($"Row {r.CtrlId} saved as {row.Mode}." + (r.SecretHash == null ? "" :
                "\n\nThe phone gets the change at its next renewal. If it is needed now: Re-issue activation, then press Activate on the phone."));
    }

    // Delete = the client's tables first (RegisterForm, which holds the client login and the Phone ID key), then the MOBILE_CONTROL row
    async Task DeleteAsync()
    {
        if (Selected() is not { } r) return;
        var sameId = _all.Where(x => x.IsPhoneRow && x.CtrlId != r.CtrlId && x.PhoneKey == r.PhoneKey).ToList();
        using (var d = new RegisterForm(r, Font, _db, sameId))
            if (d.ShowDialog(this) != DialogResult.OK) return;
        await Run("Deleting", async repo => await repo.DeletePhone(r.CtrlId) ? r.CtrlId : null);
    }

    async Task SetStatusAsync(bool active)
    {
        if (Selected() is not { } r) return;
        if (Ask(active ? $"Re-enable phone {r.PhoneKey} of {r.ClientName}?"
                : $"Deactivate phone {r.PhoneKey} of {r.ClientName}?\n\nIt stops at its next renewal at API 1. To stop it sooner, also use Register at client > Remove phone."))
            await Run("Changing the status", async repo => await repo.SetStatus(r.CtrlId, active) ? r.CtrlId : null);
    }

    async Task ReissueAsync()
    {
        if (Selected() is not { } r) return;
        if (Ask($"Re-issue the activation of phone {r.PhoneKey}?\n\nIts current secret key stops working; the phone must press Activate again."))
            await Run("Re-issuing", async repo => await repo.ClearSecret(r.CtrlId) ? r.CtrlId : null);
    }
}
