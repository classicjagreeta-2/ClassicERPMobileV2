using Mobile.Common;

namespace ClassicStaffMaster;

// Classic Staff Master: the ONLY way a phone becomes active (agreed 08-Dec-2026, sql\14_phone_activation.sql).
// Lists the per-phone rows of CLASSICNEW.MOBILE_CONTROL; adds (New / Activate phone) a Phone ID for a company (one row per phone,
// ACTIVATED_BY = CLASSIC), deletes a phone row, deactivates / re-enables it, re-issues the activation (the phone may collect a new secret key), registers the phone in the client's
// USER_JAG (encrypted), and - only when switched on in appsettings.json - decodes the phone's secret key.
public sealed class MainForm : Form
{
    public const string ActivatedBy = "CLASSIC";   // ACTIVATED_BY of every phone activated here (fixed)

    readonly StaffSettings _s = StaffSettings.Load();
    readonly StaffConfig _cfg = StaffConfig.Load();
    ControlRepository? _repo;
    List<ControlRow> _all = new();

    string _dbName = "";   // database connected to now (CLASSICDEV / VSPLCLIENT / ...), "" = none
    readonly Label _dbLabel = new() { AutoSize = true, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Margin = new Padding(6, 9, 10, 0), Text = "Not connected" };
    readonly Label _dbInfo = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 11, 10, 0) };
    readonly TextBox _filter = new() { PlaceholderText = "type to filter by Phone ID, company, LOCA or unit" };
    readonly CheckBox _showInactive = new() { Text = "Show deactivated", AutoSize = true, Checked = true };
    readonly Button _connect = new() { Text = "Choose database..." }, _refresh = new() { Text = "Refresh", Enabled = false };
    // toolbar (first element of the window); buttons that do not apply yet are greyed out
    readonly ToolStripButton _close = Ui.Tool("Close", 0xE711, enabled: true);
    readonly ToolStripButton _new = Ui.Tool("New", 0xE710);
    readonly ToolStripButton _edit = Ui.Tool("Edit", 0xE70F);
    readonly ToolStripButton _delete = Ui.Tool("Delete", 0xE74D);
    readonly ToolStripButton _activate = Ui.Tool("Activate phone...", 0xE8EA);
    readonly ToolStripButton _deactivate = Ui.Tool("Deactivate", 0xE71A);
    readonly ToolStripButton _enable = Ui.Tool("Re-enable", 0xE768);
    readonly ToolStripButton _reissue = Ui.Tool("Re-issue activation", 0xE72C);
    readonly ToolStripButton _client = Ui.Tool("Register at client...", 0xE77B);
    readonly ToolStripButton _decode = Ui.Tool("Decode secret key", 0xE8D7);
    readonly ToolStripLabel _mode = new("VIEW") { Alignment = ToolStripItemAlignment.Right, BackColor = Color.FromArgb(60, 74, 102), ForeColor = Color.White, Margin = new Padding(6, 8, 6, 8), Padding = new Padding(8, 0, 8, 0) };
    readonly ToolStrip _bar = new() { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, ShowItemToolTips = true, Padding = new Padding(4, 2, 4, 2) };
    readonly Label _showing = new() { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8, 5, 8, 5), Text = "Showing 0" };
    readonly DataGridView _grid = new()
    {
        ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false, AutoGenerateColumns = false,
        BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        ScrollBars = ScrollBars.Both
    };
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Not connected." };

    public MainForm()
    {
        Text = "Classic Staff Master - phone activation (ClassicERP Mobile)";
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f); StartPosition = FormStartPosition.CenterScreen; MinimumSize = new Size(1000, 560);

        var db = new GroupBox { Text = "Classic database (CLASSICNEW) - where the data comes from", Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 8) };
        var dbFlow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
        Ui.Btn(_connect); dbFlow.Controls.Add(_connect); dbFlow.Controls.Add(_dbLabel); dbFlow.Controls.Add(_dbInfo);
        db.Controls.Add(dbFlow);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(4) };
        _filter.Width = 420; _filter.Margin = new Padding(4, 4, 8, 4); _showInactive.Margin = new Padding(4, 7, 8, 4); Ui.Btn(_refresh);
        top.Controls.AddRange(new Control[] { _filter, _showInactive, _refresh });

        void Col(string name, string header, bool fill = false)
        {
            var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header };
            if (fill) { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = 180; }
            _grid.Columns.Add(c);
        }
        Col("id", "Id"); Col("phone", "Phone ID"); Col("company", "Company", fill: true); Col("loca", "LOCA"); Col("unit", "Unit"); Col("status", "Status");
        Col("from", "Valid from"); Col("to", "Valid to"); Col("on", "Activated on"); Col("by", "Activated by"); Col("key", "Key collected");
        Col("renew", "Last renewed"); Col("apk", "APK release");
        _grid.DefaultCellStyle.Padding = new Padding(2);
        var slate = Color.FromArgb(60, 74, 102);   // #3c4a66
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = slate, SelectionBackColor = slate, ForeColor = Color.White, SelectionForeColor = Color.White,
            Font = new Font(Font, FontStyle.Bold), Padding = new Padding(2, 4, 2, 4) };
        _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(246, 248, 251);
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(214, 228, 247); _grid.DefaultCellStyle.SelectionForeColor = Color.Black;
        _grid.GridColor = Color.FromArgb(214, 219, 227);

        _bar.Renderer = new ToolbarRenderer { Danger = _delete };
        foreach (var b in new[] { _close, _new, _edit, _delete, _activate, _deactivate, _enable, _reissue, _client, _decode })
        {
            b.Image = Ui.Glyph((int)b.Tag!, LogicalToDeviceUnits(16), b == _delete ? Color.FromArgb(185, 28, 28) : slate);
            _bar.Items.Add(b); _bar.Items.Add(new ToolStripSeparator());
        }
        _bar.Items.Add(_mode);
        _new.ToolTipText = "Add a new phone row: type all its details, or copy them from an existing row";
        _edit.ToolTipText = "Change the selected phone row, or make it active again (company rows are edited in MobileKeyManager)";
        _delete.ToolTipText = "Delete the selected row for good (a company row: its login must be typed first)";
        var title = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Padding = new Padding(8, 6, 8, 4) };
        var icon = new PictureBox { Size = new Size(38, 38), SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Color.FromArgb(225, 234, 248), Image = Ui.Glyph(0xE8EA, LogicalToDeviceUnits(22), slate) };
        title.Controls.Add(icon, 0, 0); title.SetRowSpan(icon, 2);
        title.Controls.Add(new Label { Text = "Classic Staff Master", AutoSize = true, Font = new Font(Font.FontFamily, 12f, FontStyle.Bold), Margin = new Padding(6, 0, 0, 0) }, 1, 0);
        title.Controls.Add(new Label { Text = "Phones activated for each company (MOBILE_CONTROL)", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(6, 0, 0, 0) }, 1, 1);
        _decode.ToolTipText = _cfg.CanDecode ? "Shows the secret key the phone collected (only phones activated while API 1 had Gateway__SecretEncKey)."
            : "Off. Switch it on in appsettings.json next to ClassicStaffMaster.exe: AllowSecretDecode = true and SecretEncKey = the key of API 1.";
        var strip = new StatusStrip { SizingGrip = false }; strip.Items.Add(_status);

        Controls.Add(_grid); Controls.Add(_showing); Controls.Add(top); Controls.Add(db); Controls.Add(title); Controls.Add(_bar); Controls.Add(strip);

        _connect.Click += async (_, _) => await ConnectAsync();
        Shown += async (_, _) => await ConnectAsync();   // ask CLASSICDEV or VSPLCLIENT at start
        _refresh.Click += async (_, _) => await LoadAsync();
        _filter.TextChanged += (_, _) => Fill();
        _showInactive.CheckedChanged += (_, _) => Fill();
        _grid.SelectionChanged += (_, _) => UpdateButtons();
        // click on the empty area below the rows (or Esc) = no row selected
        _grid.MouseDown += (_, e) => { if (_grid.HitTest(e.X, e.Y).Type == DataGridViewHitTestType.None) _grid.ClearSelection(); };
        _grid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) _grid.ClearSelection(); };
        _close.Click += (_, _) => Close();
        _new.Click += async (_, _) => await NewAsync();
        _edit.Click += async (_, _) => await EditAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _activate.Click += async (_, _) => await ActivateAsync(Selected());
        _deactivate.Click += async (_, _) => await SetStatusAsync(false);
        _enable.Click += async (_, _) => await SetStatusAsync(true);
        _reissue.Click += async (_, _) => await ReissueAsync();
        _client.Click += (_, _) => { if (Selected() is { } r) { using var d = new ClientDialog(r, Font, _dbName == "" ? null : (_dbName, _s.Host, int.TryParse(_s.Port, out var cp) ? cp : 1521)); d.ShowDialog(this); } };
        _decode.Click += async (_, _) => await DecodeAsync();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var wa = Screen.FromControl(this).WorkingArea;
        Size = new Size(Math.Max(MinimumSize.Width, Math.Min((int)(wa.Width * 0.95), LogicalToDeviceUnits(1300))),
                        Math.Max(MinimumSize.Height, Math.Min((int)(wa.Height * 0.90), LogicalToDeviceUnits(720))));
        CenterToScreen();
    }

    // ---------------------------------------------------------------- connection / list
    async Task ConnectAsync()
    {
        using var dlg = new DatabaseDialog(_s, Font);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;   // Cancel keeps the database in use
        _s.Host = dlg.Host; _s.Port = dlg.Port.ToString(); _s.Service = dlg.Service; _s.User = dlg.User; _s.Save();   // never the password
        _repo = null; _all = new(); Fill();   // nothing of the previous database stays on screen
        _dbName = dlg.Service;
        ShowDatabase(dlg.User, dlg.Host, dlg.Port);
        // built with the builder so a password with ; = or quotes is passed through unchanged
        var cs = new Oracle.ManagedDataAccess.Client.OracleConnectionStringBuilder
            { UserID = dlg.User, Password = dlg.Password, DataSource = $"//{dlg.Host}:{dlg.Port}/{dlg.Service}", ConnectionTimeout = 20 }.ConnectionString;
        _repo = new ControlRepository(cs);
        await LoadAsync();
    }

    // says on screen, in the title bar and in the status line which database the rows come from (and so which one is changed)
    void ShowDatabase(string? user = null, string? host = null, int port = 0)
    {
        _dbLabel.Text = _dbName == "" ? "Not connected" : _dbName;
        _dbLabel.ForeColor = _dbName == "" ? SystemColors.ControlText : Color.FromArgb(185, 28, 28);
        _dbInfo.Text = _dbName == "" || host == null ? "" : $"{user}@{host}:{port}/{_dbName}";
        Text = "Classic Staff Master - phone activation (ClassicERP Mobile)" + (_dbName == "" ? "" : " - " + _dbName);
    }

    async Task LoadAsync(long? select = null)
    {
        if (_repo == null) return;
        try
        {
            UseWaitCursor = true; _status.Text = "Reading MOBILE_CONTROL...";
            _all = await _repo.ListAll();
            _refresh.Enabled = true;
            Fill(select);
            var phones = _all.Count(r => r.IsPhoneRow);
            _status.Text = $"Connected to {_dbName} - {phones + _all.Count(IsCompanyLock)} phone(s), {_all.Count(r => !r.IsPhoneRow && r.Active)} active company row(s)." +
                           (_cfg.CanDecode ? "   Decode secret key is ON." : "");
        }
        catch (Exception ex)
        {
            var failed = _dbName;
            _repo = null; _refresh.Enabled = false; _all.Clear(); Fill(); _dbName = ""; ShowDatabase();
            _status.Text = "Not connected.";
            MessageBox.Show(this, $"Could not read MOBILE_CONTROL in {failed} (has sql\\14_phone_activation.sql been run?):\n" + Ui.FirstLine(ex.Message), Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { UseWaitCursor = false; }
    }

    void Fill(long? select = null)
    {
        var keep = select ?? Selected()?.CtrlId;
        var f = _filter.Text.Trim();
        _grid.Rows.Clear();
        // phone rows (Activate phone...) and company rows locked to one phone (MOBILE_CONTROL.PHONE_ID on a USER_ID row): view only
        foreach (var r in _all.Where(r => (r.IsPhoneRow || IsCompanyLock(r)) && (r.Active || _showInactive.Checked))
                     .Where(r => f == "" || $"{r.PhoneId} {r.PhoneKey} {r.ClientName} {r.UserId} {r.Loca} {r.Unit}".Contains(f, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(r => r.ClientName).ThenByDescending(r => r.ActivatedOn))
        {
            var lockRow = IsCompanyLock(r);
            var status = r.Active ? "Active" : "Deactivated";
            var i = _grid.Rows.Add(r.CtrlId, r.PhoneId, r.ClientName, r.Loca, r.Unit ?? "-", status,
                D(r.ActiveDate), D(r.Validity), r.ActivatedOn?.ToString("dd-MMM-yyyy HH:mm") ?? "", lockRow ? $"user {r.UserId}" : r.ActivatedBy ?? "",
                r.SecretHash == null ? "No" : "Yes", r.LastRenewed?.ToString("dd-MMM-yyyy HH:mm") ?? "", r.ApkRelease ?? "");
            _grid.Rows[i].Tag = r;
            if (r.CtrlId == keep) _grid.Rows[i].Selected = true;
            if (!r.Active) _grid.Rows[i].DefaultCellStyle.ForeColor = SystemColors.GrayText;
            else if (lockRow) _grid.Rows[i].DefaultCellStyle.BackColor = Color.FromArgb(255, 248, 225);
        }
        _showing.Text = $"Showing {_grid.Rows.Count}";
        // no row chosen yet = nothing selected, so Activate phone opens empty for a new phone
        if (keep == null || !_grid.Rows.Cast<DataGridViewRow>().Any(g => g.Selected && (g.Tag as ControlRow)?.CtrlId == keep)) _grid.ClearSelection();
        UpdateButtons();
    }

    static bool IsCompanyLock(ControlRow r) => !string.IsNullOrWhiteSpace(r.UserId) && !string.IsNullOrWhiteSpace(r.PhoneId);
    static string D(DateTime? d) => d?.ToString("dd-MMM-yyyy") ?? "";
    ControlRow? Selected() => _grid.SelectedRows.Count == 1 ? _grid.SelectedRows[0].Tag as ControlRow : null;

    void UpdateButtons()
    {
        var r = _repo == null ? null : Selected();
        if (r != null && IsCompanyLock(r)) r = null;   // company-lock rows are shown for information; the per-phone actions do not apply
        _activate.Enabled = _repo != null && Selected() is not { Active: true };   // an active row is already activated
        _new.Enabled = _repo != null;
        _edit.Enabled = r != null;   // phone rows only
        _delete.Enabled = _repo != null && Selected() != null;   // a company row asks for its login first
        _deactivate.Enabled = r is { Active: true };
        _enable.Enabled = r is { Active: false };
        _reissue.Enabled = r is { Active: true, SecretHash: not null };
        _client.Enabled = r != null;
        _decode.Enabled = _cfg.CanDecode && r is { SecretHash: not null };   // greyed out unless switched on in appsettings.json
    }

    // ---------------------------------------------------------------- actions
    // New: a phone row with typed details (no active company row needed)
    async Task NewAsync()
    {
        if (_repo == null) return;
        using var dlg = new NewPhoneDialog(_all, Font);
        _mode.Text = "NEW";
        try { if (dlg.ShowDialog(this) != DialogResult.OK) return; }
        finally { _mode.Text = "VIEW"; }
        var row = dlg.Result;
        await InsertAsync(row.PhoneId!, row.ClientName, () => _repo.InsertPhoneRow(row, ActivatedBy));
    }

    // Edit: the details, dates and status of the selected phone row
    async Task EditAsync()
    {
        var r = Selected(); if (r is not { IsPhoneRow: true } || _repo == null) return;
        using var dlg = new NewPhoneDialog(_all, Font, r);
        _mode.Text = "EDIT";
        try { if (dlg.ShowDialog(this) != DialogResult.OK) return; }
        finally { _mode.Text = "VIEW"; }
        try
        {
            if (!await _repo.UpdatePhoneRow(dlg.Result))
            { await LoadAsync(); MessageBox.Show(this, "Nothing was saved: the row no longer exists. The list has been refreshed.", Text); return; }
            await LoadAsync(r.CtrlId);
            MessageBox.Show(this, $"Row {r.CtrlId} saved ({(dlg.Result.Active ? "active" : "deactivated")})." +
                (r.SecretHash == null || !dlg.Result.Active ? "" : "\n\nThe phone gets the changes at its next renewal. If it shows the Activate screen, or needs them now: " +
                    "click Re-issue activation, then press Activate on the phone."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ControlRepository.IsDuplicateLogin(ex))
        { MessageBox.Show(this, "Nothing was saved: another active row already has this phone. Deactivate it first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch (Exception ex)
        { MessageBox.Show(this, "The row could not be saved (nothing was changed):\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    // Activate phone: from = the row whose phone and company fill the form; the details are copied from an active company row
    async Task ActivateAsync(ControlRow? from)
    {
        if (_repo == null) return;
        var companies = _all.Where(r => !r.IsPhoneRow && r.Active && r.IsCurrent(DateTime.Today)).OrderBy(r => r.ClientName).ToList();
        if (companies.Count == 0) { MessageBox.Show(this, "There is no active company row (with valid dates) to copy from.\n\nUse New instead: there you can type the details yourself.", Text); return; }
        using var dlg = new ActivateDialog(companies, Font, from);
        _mode.Text = "NEW";
        try { if (dlg.ShowDialog(this) != DialogResult.OK) return; }
        finally { _mode.Text = "VIEW"; }
        await InsertAsync(dlg.PhoneId, dlg.Company.ClientName, () => _repo.InsertPhone(dlg.Company.CtrlId, dlg.PhoneId, dlg.ValidFrom, dlg.ValidTo, ActivatedBy));
    }

    async Task InsertAsync(string phoneId, string company, Func<Task<long>> insert)
    {
        if (_repo == null) return;
        try
        {
            var existing = await _repo.FindByPhone(phoneId);
            if (existing is { Active: true })
            {
                MessageBox.Show(this, $"Phone {existing.PhoneKey} is already active for {existing.ClientName} (Id {existing.CtrlId}).\nDeactivate that row first.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var id = await insert();
            await LoadAsync(id);
            MessageBox.Show(this, $"Phone {PhoneIds.Key(phoneId)} activated for {company} (Id {id}).\n\n" +
                                  "Next: register it at the client (USER_JAG, and M_MACHINE), then the user presses Activate on the phone.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ControlRepository.IsDuplicateLogin(ex))
        { MessageBox.Show(this, "This phone already has an active row. Refresh the list.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch (Exception ex)
        { MessageBox.Show(this, "The phone could not be activated (nothing was changed):\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    async Task DeleteAsync()
    {
        var r = Selected(); if (r == null || _repo == null) return;
        if (!r.IsPhoneRow) { await DeleteCompanyAsync(r); return; }
        var q = $"Delete the row of phone {r.PhoneKey} for {r.ClientName} (Id {r.CtrlId}, {(r.Active ? "ACTIVE" : "deactivated")})?\n\n" +
                "The row is removed for good and cannot be brought back. To stop a phone but keep its record, use Deactivate instead.\n\n" +
                (r.Active ? "The phone stops at its next renewal at API 1. " : "") +
                "Its registration at the client is not removed: if it is registered there, first use Register at client > Remove phone.";
        if (MessageBox.Show(this, q, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            var done = await _repo.DeletePhone(r.CtrlId);
            await LoadAsync();
            if (!done) MessageBox.Show(this, "Nothing was deleted: the row no longer exists, or is no longer a phone row. The list has been refreshed.", Text);
        }
        catch (Exception ex)
        { MessageBox.Show(this, "The row could not be deleted (nothing was changed):\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    // a company row: its login, password, keys and own setup rows go for good, so the login must be typed
    async Task DeleteCompanyAsync(ControlRow r)
    {
        if (_repo == null) return;
        try
        {
            var setup = await _repo.CountCompanySetup(r.CtrlId);
            using var dlg = new DeleteCompanyDialog(r, setup, Font);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            var done = await _repo.DeleteCompany(r.CtrlId, r.UserId);
            await LoadAsync();
            if (!done) MessageBox.Show(this, "Nothing was deleted: the row no longer exists, or its login has changed. The list has been refreshed.", Text);
        }
        catch (Exception ex)
        { MessageBox.Show(this, "The company row could not be deleted (nothing was changed):\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    async Task SetStatusAsync(bool active)
    {
        var r = Selected(); if (r == null || _repo == null) return;
        var q = active
            ? $"Re-enable phone {r.PhoneKey} for {r.ClientName}?"
            : $"Deactivate phone {r.PhoneKey} for {r.ClientName}?\n\nIt stops at its next renewal at API 1. To stop it sooner, also remove it from the client's USER_JAG (Register at client > Remove).";
        if (MessageBox.Show(this, q, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            if (!await _repo.SetStatus(r.CtrlId, active)) { MessageBox.Show(this, "The row no longer exists. Refresh the list.", Text); return; }
            await LoadAsync(r.CtrlId);
        }
        catch (Exception ex) when (ControlRepository.IsDuplicateLogin(ex))
        { MessageBox.Show(this, "Another active row already has this phone. Deactivate it first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch (Exception ex)
        { MessageBox.Show(this, "Could not change the status:\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    async Task ReissueAsync()
    {
        var r = Selected(); if (r == null || _repo == null) return;
        if (MessageBox.Show(this, $"Re-issue the activation of phone {r.PhoneKey}?\n\nIts current secret key stops working; the phone must press Activate again " +
                                  "(reinstalled app, new phone with the same ID, lost key).", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            await _repo.ClearSecret(r.CtrlId);
            await LoadAsync(r.CtrlId);
        }
        catch (Exception ex) { MessageBox.Show(this, "Could not re-issue:\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    // only when appsettings.json has AllowSecretDecode = true and the SecretEncKey of API 1
    async Task DecodeAsync()
    {
        var r = Selected(); if (r == null || _repo == null || !_cfg.CanDecode) return;
        if (MessageBox.Show(this, $"Show the secret key of phone {r.PhoneKey}?\n\nAnyone with this key and the Phone ID can renew as this phone.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            var enc = await _repo.ReadSecretEnc(r.CtrlId);
            if (enc == null)
            {
                MessageBox.Show(this, "No encrypted copy of this phone's key is stored: it was activated while API 1 had no Gateway__SecretEncKey.\n" +
                                      "Only the one-way hash exists, which cannot be decoded. Use Re-issue activation if the phone needs a new key.", Text);
                return;
            }
            var secret = SecretVault.Open(_cfg.SecretEncKey, enc);
            if (secret == null) { MessageBox.Show(this, "The key could not be decoded: SecretEncKey in appsettings.json is not the key API 1 used.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            ShowSecret(r, secret);
        }
        catch (Exception ex) { MessageBox.Show(this, "Could not read the key:\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void ShowSecret(ControlRow r, string secret)
    {
        using var f = Ui.Dialog($"Secret key of phone {r.PhoneKey}", Font);
        var box = new TextBox { Text = secret, ReadOnly = true, Width = 460, Font = new Font("Consolas", 10f) };
        var copy = new Button { Text = "Copy (cleared after 60 s)" }; var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
        Ui.Btn(copy); Ui.Btn(close);
        copy.Click += (_, _) => ClipboardGuard.Copy(secret);
        var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top }; bar.Controls.AddRange(new Control[] { copy, close });
        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1 };
        root.Controls.Add(box, 0, 0); root.Controls.Add(bar, 0, 1);
        f.Controls.Add(root); f.CancelButton = close;
        f.ShowDialog(this);
    }
}
