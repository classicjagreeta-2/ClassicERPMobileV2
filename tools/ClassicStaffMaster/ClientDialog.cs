using Mobile.Common;
using Oracle.ManagedDataAccess.Client;

namespace ClassicStaffMaster;

// Register at client: ONE step writes the phone, ENCRYPTED (HMAC-SHA256 with the client's DataApi__PhoneIdKey), into the client's
// USER_JAG for one ERP user AND onto the chosen machine of <company schema>.M_MACHINE (the same value), in one transaction.
// Remove clears it from the user and from every machine of that LOCA / UNIT that carries it.
// When the client's database has PhoneCheck=Machine (sql\20_phone_check_by_machine.sql), only the machine is written: any ERP user can log in on a
// registered phone, so one user can use several phones. Otherwise a user has one phone, in USER_JAG.
// The client database login and the Phone ID key are typed in and kept in memory for this session only, never saved.
public sealed class ClientDialog : Form
{
    // remembered while the program runs (not on disk), so several phones of one client can be registered in a row
    static string? s_host, s_service, s_user, s_schema, s_column, s_key; static int s_port = 1521; static bool s_plain;

    readonly ControlRow _phone;
    readonly TextBox _host = new(), _service = new(), _user = new(), _pass = new() { UseSystemPasswordChar = true };
    readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535 };
    readonly TextBox _schema = new(), _column = new(), _erpUser = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 30 };
    readonly TextBox _key = new() { UseSystemPasswordChar = true, PlaceholderText = "DataApi__PhoneIdKey of this client's API 2 (32+ characters)" };
    readonly CheckBox _plain = new() { Text = "Phone ID in clear (test database only)", AutoSize = true };
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    // M_MACHINE (company schema): the machines of the LOCA / UNIT typed here (filled in from the phone's row, can be changed)
    readonly TextBox _companySchema = new() { CharacterCasing = CharacterCasing.Upper };
    readonly TextBox _loca = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 30 };
    readonly TextBox _unit = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 30, PlaceholderText = "blank = every unit of the LOCA" };
    readonly ComboBox _machine = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Label _machineInfo = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    List<(string Code, string Desc, string? Phone)> _machines = new();
    bool _machineOnly;               // read by Load machines: PhoneCheck=Machine, USER_JAG is not written
    bool _loaded;                    // Load machines has run for the current schema / LOCA / UNIT
    MachinePhone.Scope? _scope;      // null after loading = the company schema has no usable M_MACHINE (user only)
    string? _scopeSchema;

    // connected = the database Staff Master is connected to: the client database defaults to it (editable)
    public ClientDialog(ControlRow phone, Font font, (string Service, string Host, int Port)? connected = null)
    {
        _phone = phone;
        Text = $"Register phone {phone.PhoneKey} at the client - {phone.ClientName}"; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink; AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; Font = font;
        Padding = new Padding(14, 12, 14, 0);

        if (connected is { } c) { _host.Text = c.Host; _port.Value = Math.Clamp(c.Port, 1, 65535); _service.Text = c.Service; }
        else { _host.Text = s_host ?? phone.IpAddress; _port.Value = Math.Clamp(s_host != null ? s_port : phone.DatabasePort, 1, 65535); _service.Text = s_service ?? phone.DatabaseName; } _user.Text = s_user ?? ""; _schema.Text = s_schema ?? "CLASSICNEW";
        // a column name only: a remembered value that is not one (e.g. a Phone ID typed by mistake) falls back to PHONE_ID
        _column.Text = s_column != null && Ident.IsValid(s_column.ToUpperInvariant()) ? s_column : "PHONE_ID"; _key.Text = s_key ?? ""; _plain.Checked = s_plain;
        _companySchema.Text = phone.SchemaName; _loca.Text = phone.Loca?.Trim() ?? "";
        _unit.Text = phone.Mode == AppMode.MVC ? phone.Unit?.Trim() ?? "" : "";

        // ---- 1. client database and user
        var t = Ui.Grid(400); t.Dock = DockStyle.None;
        Ui.Put(t, "Client DB host", _host); Ui.Put(t, "Port", _port); Ui.Put(t, "Service", _service);
        Ui.Put(t, "DB user", _user); Ui.Put(t, "DB password", _pass);
        Ui.Put(t, "USER_JAG schema", _schema); Ui.Put(t, "Column name in USER_JAG", _column);
        Ui.Put(t, "", new Label { Text = "The column that stores the phone (normally PHONE_ID) - not the Phone ID itself", AutoSize = true, ForeColor = SystemColors.GrayText });
        Ui.Put(t, "ERP user (USER_ORA)", _erpUser); Ui.Put(t, "Phone ID key", _key); Ui.Put(t, "", _plain);
        Ui.Put(t, "Phone ID", new Label { Text = $"{phone.PhoneId}   (stored encrypted)", AutoSize = true });
        var ubox = Box("1. Client database and user (USER_JAG)", t, null);

        // ---- 2. machine
        var m = Ui.Grid(360); m.Dock = DockStyle.None;
        Ui.Put(m, "Company schema", _companySchema);
        Ui.Put(m, "LOCA", _loca);
        Ui.Put(m, "Unit", _unit);
        Ui.Put(m, "Machine", _machine);
        Ui.Put(m, "", _machineInfo);
        var load = new Button { Text = "Load machines" }; Ui.Btn(load);
        var mbar = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(0, 6, 0, 0) }; mbar.Controls.Add(load);
        var mbox = Box("2. Machine (M_MACHINE of the company schema)", m, mbar);
        _machineInfo.Text = "Fill in the client database login on the left, then Load machines.";
        foreach (var tb in new[] { _companySchema, _loca, _unit }) tb.TextChanged += (_, _) => Unload();
        load.Click += async (_, _) => await LoadMachinesAsync();
        _machine.SelectedIndexChanged += (_, _) => ShowMachine();

        // ---- actions (both tables at once) + Close
        var register = new Button { Text = "Register phone" }; var remove = new Button { Text = "Remove phone" };
        var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
        foreach (var b in new[] { register, remove, close }) Ui.Btn(b);
        close.Margin = new Padding(40, 4, 0, 4);
        var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 2, 0, 4) };
        bar.Controls.AddRange(new Control[] { register, remove, close });
        var strip = new StatusStrip { SizingGrip = false, Dock = DockStyle.Fill }; strip.Items.Add(_status);
        // the two sections side by side: one above the other was taller than a 1080 screen at 150 %
        ubox.Anchor = mbox.Anchor = AnchorStyles.Left | AnchorStyles.Top; ubox.Margin = new Padding(0, 0, 10, 8);
        var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
        root.Controls.Add(ubox, 0, 0); root.Controls.Add(mbox, 1, 0); root.Controls.Add(bar, 0, 1); root.Controls.Add(strip, 0, 2);
        root.SetColumnSpan(bar, 2); root.SetColumnSpan(strip, 2);
        Controls.Add(root);
        CancelButton = close;
        _status.Text = "The database login and the key are not saved.";

        var tip = new ToolTip { AutoPopDelay = 15000 };
        tip.SetToolTip(load, "Reads the machines of this LOCA (and Unit) from M_MACHINE of the company schema.");
        tip.SetToolTip(register, "Writes this phone (encrypted) into USER_JAG of the ERP user AND onto the chosen machine, in one step. " +
                                 "Replaces the user's previous phone and the machine's previous phone; takes this phone off any other machine / user. " +
                                 "Where phones are checked by machine only, USER_JAG is not changed and a user can use several phones.");
        tip.SetToolTip(remove, "Clears the ERP user's phone in USER_JAG and takes this phone off every machine of this LOCA / Unit, in one step. " +
                               "The phone is refused from its next token refresh.");
        tip.SetToolTip(close, "Closes this window. Close changes nothing.");
        register.Click += async (_, _) => await RunAsync(register: true);
        remove.Click += async (_, _) => await RunAsync(register: false);
        FormClosing += (_, _) =>
        {
            s_host = _host.Text.Trim(); s_port = (int)_port.Value; s_service = _service.Text.Trim(); s_user = _user.Text.Trim();
            s_schema = _schema.Text.Trim(); s_column = _column.Text.Trim(); s_key = _key.Text; s_plain = _plain.Checked;
        };
    }

    // a smaller screen: never larger than its working area (without the taskbar); scroll bars reach the rest
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var wa = Screen.FromControl(this).WorkingArea;
        if (Width > wa.Width || Height > wa.Height)
        {
            var size = new Size(Math.Min(wa.Width, Width + SystemInformation.VerticalScrollBarWidth), Math.Min(wa.Height, Height + SystemInformation.HorizontalScrollBarHeight));
            AutoSize = false; AutoScroll = true; Size = size;
        }
        Location = new Point(Math.Clamp(Left, wa.Left, Math.Max(wa.Left, wa.Right - Width)), Math.Clamp(Top, wa.Top, Math.Max(wa.Top, wa.Bottom - Height)));
    }

    static GroupBox Box(string title, Control grid, Control? buttons)
    {
        var box = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 6),
                                 Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 0, 8) };
        var inner = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Location = new Point(8, 22) };
        inner.Controls.Add(grid, 0, 0); if (buttons != null) inner.Controls.Add(buttons, 0, 1);
        box.Controls.Add(inner);
        return box;
    }

    static OracleCommand Cmd(OracleConnection con, BuiltQuery q, OracleTransaction? tx = null)
    {
        var c = con.CreateCommand(); c.BindByName = true; c.CommandText = q.Sql; c.CommandTimeout = 30;
        foreach (var (k, v) in q.Binds) c.Parameters.Add(k, OracleDbType.Varchar2).Value = v ?? DBNull.Value;
        if (tx != null) c.Transaction = tx;
        return c;
    }

    // one update; its rows are locked first with a short wait, so a row held by another session is reported instead of waited for
    async Task<int> SetAsync(OracleConnection con, OracleTransaction tx, BuiltQuery update)
    {
        _status.Text = $"Saving {update.Sql.Split(' ')[1]}...";
        using (var l = Cmd(con, RowLock.For(update), tx)) await l.ExecuteScalarAsync();
        using var u = Cmd(con, update, tx);
        return await u.ExecuteNonQueryAsync();
    }

    // the user's phones as kept in USER_JAG now (all rows of the user, comma separated), without this phone (stored or in clear); null = none left
    async Task<string?> WithoutThisPhoneAsync(OracleConnection con, OracleTransaction? tx, string schema, string column, string user, string? stored)
    {
        var values = new List<string?>();
        using (var c = Cmd(con, UserJagPhone.PhoneOf(schema, column, user), tx))
        using (var rd = await c.ExecuteReaderAsync())
            while (await rd.ReadAsync()) values.Add(rd.IsDBNull(0) ? null : rd.GetString(0));
        var drop = new[] { _phone.PhoneKey!, stored == null ? "" : PhoneIds.Key(stored) };
        return PhoneList.Join(PhoneList.Merge(values).Where(p => !drop.Contains(p)));
    }

    // the value written to USER_JAG and M_MACHINE: HMAC with the client's Phone ID key, or the plain Phone ID when "in clear" is ticked;
    // null = no valid key typed in
    string? StoredPhone() =>
        _plain.Checked ? PhoneIds.Stored(_phone.PhoneKey!, "Plain", "")
        : _key.Text.Length >= PhoneIds.MinKeyLength ? PhoneIds.Stored(_phone.PhoneKey!, "Hmac", _key.Text) : null;

    const string KeyMissing = "Enter the client's Phone ID key ({0}+ characters, the same as DataApi__PhoneIdKey on its API 2).";

    static string Short(string? v) => string.IsNullOrEmpty(v) ? "" : v.Length > 20 ? v[..12] + "..." : v;

    string? LoginMissing() =>
        _host.Text.Trim() == "" || _service.Text.Trim() == "" || _user.Text.Trim() == "" || _pass.Text == ""
            ? "Fill in the client database host, service, user and password." : null;

    string Cs() => $"User Id={_user.Text.Trim()};Password={_pass.Text};Data Source=//{_host.Text.Trim()}:{(int)_port.Value}/{_service.Text.Trim()};Connection Timeout=30";

    string? CompanySchema()
    {
        var s = _companySchema.Text.Trim();
        return Ident.IsValid(s) ? s : null;
    }

    string Where() => _loca.Text.Trim() + (_unit.Text.Trim() == "" ? "" : " / " + _unit.Text.Trim());

    // the machine list no longer matches what is typed: load again before Register / Remove
    void Unload()
    {
        if (!_loaded && _machines.Count == 0) return;
        _loaded = false; _scope = null; _machines.Clear(); _machine.Items.Clear();
        _machineInfo.Text = "Schema / LOCA / Unit changed: Load machines again.";
    }

    // this phone, encrypted or still in plain text from before
    bool IsThisPhone(string? onMachine)
    {
        var k = PhoneIds.Key(onMachine); var stored = StoredPhone();
        return k.Length > 0 && (k == _phone.PhoneKey || (stored != null && k == stored));
    }

    void ShowMachine()
    {
        if (_machine.SelectedIndex < 0) return;
        var mc = _machines[_machine.SelectedIndex];
        _machineInfo.Text = string.IsNullOrEmpty(mc.Phone) ? "No phone on this machine."
            : IsThisPhone(mc.Phone) ? (PhoneIds.Key(mc.Phone) == _phone.PhoneKey ? "This phone is on this machine (still in plain text: Register encrypts it)." : "This phone is on this machine.")
            : $"Another phone is on this machine ({Short(mc.Phone)}): Register replaces it.";
    }

    // which M_MACHINE rows to use: null = no usable M_MACHINE in the schema; throws a message for the person when LOCA / Unit cannot be applied
    async Task<MachinePhone.Scope?> ReadScopeAsync(OracleConnection con, string schema)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var c = Cmd(con, MachinePhone.Columns(schema)))
        using (var rd = await c.ExecuteReaderAsync()) while (await rd.ReadAsync()) cols.Add(rd.GetString(0));
        if (!cols.Contains("PHONE_ID") || !cols.Contains("CODE")) return null;
        var loca = _loca.Text.Trim(); var unit = _unit.Text.Trim();
        if (loca != "" && !cols.Contains("LOCA")) throw new InvalidOperationException($"{schema}.M_MACHINE has no LOCA column: clear LOCA to use every machine.");
        if (unit != "" && !cols.Contains("UNIT")) throw new InvalidOperationException($"{schema}.M_MACHINE has no UNIT column: clear Unit.");
        if (loca == "" && cols.Contains("LOCA")) throw new InvalidOperationException("Enter the LOCA.");
        return new MachinePhone.Scope(loca == "" ? null : loca, unit == "" ? null : unit);
    }

    // PhoneCheck=Machine in this client's database? Not readable (no table here, or no rights) = no: one phone per user.
    static async Task<bool> MachineOnlyAsync(OracleConnection con, string schema)
    {
        try
        {
            using var c = Cmd(con, UserJagPhone.CheckedByMachine(schema));
            return await c.ExecuteScalarAsync() is { } v and not DBNull && Convert.ToInt32(v) == 1;
        }
        catch (OracleException ex) when (ex.Number is 942 or 1031) { return false; }
    }

    async Task LoadMachinesAsync()
    {
        var why = LoginMissing() ?? (CompanySchema() == null ? "Enter the company schema (where M_MACHINE is)." : null);
        if (why != null) { MessageBox.Show(this, why, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        var schema = CompanySchema()!; var jag = _schema.Text.Trim().ToUpperInvariant();
        if (!Ident.IsValid(jag)) { MessageBox.Show(this, "USER_JAG schema must be a plain Oracle name (e.g. CLASSICNEW).", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        try
        {
            UseWaitCursor = true; _status.Text = "Reading M_MACHINE...";
            using var con = new OracleConnection(Cs());
            await con.OpenAsync();
            _machines = new(); _machine.Items.Clear();
            _machineOnly = await MachineOnlyAsync(con, jag);
            _erpUser.Enabled = !_machineOnly; _erpUser.PlaceholderText = _machineOnly ? "not needed: any ERP user can log in on this phone" : "";
            if (_machineOnly) _erpUser.Text = "";
            _scope = await ReadScopeAsync(con, schema); _scopeSchema = schema; _loaded = true;
            if (_scope == null)
            {
                _machineInfo.Text = $"{schema}.M_MACHINE not found, or it has no PHONE_ID / CODE column (or no SELECT grant): " + (_machineOnly ? "the phone cannot be registered." : "Register writes USER_JAG only.");
                _status.Text = "No machine master.";
                return;
            }
            using (var c = Cmd(con, MachinePhone.List(schema, _scope)))
            using (var rd = await c.ExecuteReaderAsync())
                while (await rd.ReadAsync())
                    _machines.Add((rd.IsDBNull(0) ? "" : rd.GetString(0), rd.IsDBNull(1) ? "" : rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2)));
            foreach (var mc in _machines)
                _machine.Items.Add($"{mc.Code}  -  {mc.Desc}" + (string.IsNullOrEmpty(mc.Phone) ? "" : IsThisPhone(mc.Phone) ? "   [this phone]" : "   [other phone]"));
            // preselect the machine that already has this phone, otherwise the first one without a phone
            var mine = _machines.FindIndex(mc => IsThisPhone(mc.Phone));
            var free = _machines.FindIndex(mc => string.IsNullOrEmpty(mc.Phone));
            if (_machines.Count > 0) _machine.SelectedIndex = mine >= 0 ? mine : free >= 0 ? free : 0;
            else _machineInfo.Text = $"No machine rows for {Where()} in {schema}.M_MACHINE. The ERP must create the machine first.";
            _status.Text = $"{_machines.Count} machine(s) for {Where()}" + (mine >= 0 ? $"; this phone is on {_machines[mine].Code}." : ".");
        }
        catch (InvalidOperationException ex) { _loaded = false; _status.Text = "Nothing read."; MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch (Exception ex)
        {
            _loaded = false; _status.Text = "Nothing read.";
            MessageBox.Show(this, "M_MACHINE could not be read:\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { UseWaitCursor = false; }
    }

    // Register = USER_JAG of the ERP user + the chosen machine; Remove = USER_JAG of the ERP user + every machine carrying this phone.
    // One transaction: both change, or nothing does.
    async Task RunAsync(bool register)
    {
        var erp = _erpUser.Text.Trim(); var schema = _schema.Text.Trim().ToUpperInvariant(); var column = _column.Text.Trim().ToUpperInvariant();
        var stored = StoredPhone(); var key = _phone.PhoneKey!;
        string? why = LoginMissing();
        if (why != null) { }
        else if (_loaded && !_machineOnly && erp == "") why = "Enter the ERP user (USER_JAG.USER_ORA).";
        else if (PhoneIds.Key(column) == key || PhoneIds.Key(column) == PhoneIds.Key(_phone.PhoneId))
            why = "\"Column name in USER_JAG\" holds the Phone ID. Type the column name there instead (normally PHONE_ID); the Phone ID is filled in by itself.";
        else if (!Ident.IsValid(schema)) why = "USER_JAG schema must be a plain Oracle name (e.g. CLASSICNEW).";
        else if (!Ident.IsValid(column)) why = "Column name in USER_JAG must be a plain Oracle column name (e.g. PHONE_ID).";
        else if (register && stored == null) why = string.Format(KeyMissing, PhoneIds.MinKeyLength);
        else if (!_loaded || _scopeSchema != CompanySchema()) why = "Load machines first (and choose the machine).";
        else if (_machineOnly && _scope == null) why = "This client checks phones in M_MACHINE, but the company schema has no usable M_MACHINE. Solve that first.";
        else if (_machineOnly && stored == null) why = string.Format(KeyMissing, PhoneIds.MinKeyLength);   // Remove finds the phone by its encrypted value
        else if (register && _scope != null && _machine.SelectedIndex < 0) why = $"Choose the machine. No machine for {Where()}? The ERP must create it first.";
        if (why != null) { MessageBox.Show(this, why, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        var mschema = _scopeSchema!; var mc = register && _scope != null ? _machines[_machine.SelectedIndex] : default;

        try
        {
            UseWaitCursor = true; _status.Text = "Connecting to the client database...";
            using var con = new OracleConnection(Cs());
            await con.OpenAsync();
            _status.Text = "Checking the user and the machines...";
            if (await MachineOnlyAsync(con, schema) != _machineOnly)
            { _status.Text = "Nothing changed."; MessageBox.Show(this, "The database or its phone setting is not the one the machines were read from: Load machines again.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!_machineOnly)
            using (var c = Cmd(con, UserJagPhone.UserExists(schema, erp)))
                if (Convert.ToInt32(await c.ExecuteScalarAsync()) == 0)
                { _status.Text = "Nothing changed."; MessageBox.Show(this, $"{erp} is not in {schema}.USER_JAG.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            // machines that carry this phone (encrypted, or plain from before), other than the chosen one
            var onMachines = new List<string>();
            if (_scope != null)
                foreach (var look in new[] { stored, key }.Where(v => v != null).Distinct())
                    using (var c = Cmd(con, MachinePhone.WithPhone(mschema, _scope, look!)))
                    using (var rd = await c.ExecuteReaderAsync())
                        while (await rd.ReadAsync())
                            if (!rd.IsDBNull(0) && !onMachines.Contains(rd.GetString(0)) && (!register || rd.GetString(0) != mc.Code)) onMachines.Add(rd.GetString(0));

            if (!register)
            {
                if (_machineOnly && onMachines.Count == 0)
                { _status.Text = "Nothing changed."; MessageBox.Show(this, $"Phone {key} is on no machine of {Where()} (with this Phone ID key).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                var q = _machineOnly ? $"Take phone {key} off machine(s) {string.Join(", ", onMachines)}?\n\nNobody can use this phone from its next call to API 2. Other phones keep working."
                      : $"Take this phone off {erp} in {schema}.USER_JAG (the user's other phones stay)" +
                        (onMachines.Count > 0 ? $"\nand take phone {key} off machine(s) {string.Join(", ", onMachines)}?" : "?") +
                        "\n\nThe phone is refused from its next token refresh (within 24 hours).";
                if (MessageBox.Show(this, q, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { _status.Text = "Nothing changed."; return; }
                using (var tx = con.BeginTransaction())
                {
                    if (!_machineOnly) await SetAsync(con, tx, UserJagPhone.SetPhone(schema, column, erp, await WithoutThisPhoneAsync(con, tx, schema, column, erp, stored)));
                    foreach (var o in onMachines) await SetAsync(con, tx, MachinePhone.SetPhone(mschema, _scope!, o, null));
                    tx.Commit();
                }
                Done("Removed at client", _machineOnly ? "phone " + key : erp, onMachines.Count > 0 ? $"machine(s) {string.Join(", ", onMachines)} cleared" : "");
                await LoadMachinesAsync();
                return;
            }

            // both columns must hold the encrypted value (64 characters): named here, before anything changes
            var targets = new List<(string Schema, string Table, string Column)>();
            if (!_machineOnly) targets.Add((schema, "USER_JAG", column));
            if (_scope != null) targets.Add((mschema, "M_MACHINE", "PHONE_ID"));
            foreach (var (s, t, col) in targets)
            {
                string? type = null; int len = 0;
                using (var c = Cmd(con, PhoneColumnSize.Of(s, t, col)))
                using (var rd = await c.ExecuteReaderAsync())
                    if (await rd.ReadAsync()) { type = rd.GetString(0); len = rd.IsDBNull(1) ? 0 : Convert.ToInt32(rd.GetValue(1)); }
                if (PhoneColumnSize.Problem(s, t, col, type, len, stored!) is { } bad)
                {
                    _status.Text = "Nothing changed.";
                    MessageBox.Show(this, bad + "\n\nNothing was changed.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            var others = new List<string>(); var had = new List<string>(); string? userList = null;
            if (!_machineOnly)
            {
            using (var c = Cmd(con, UserJagPhone.UsersWithPhone(schema, column, stored!)))
            using (var rd = await c.ExecuteReaderAsync())
                while (await rd.ReadAsync()) if (!rd.IsDBNull(0) && !rd.GetString(0).Equals(erp, StringComparison.OrdinalIgnoreCase)) others.Add(rd.GetString(0));
            userList = PhoneList.Add(await WithoutThisPhoneAsync(con, null, schema, column, erp, stored!), stored!);
            foreach (var p in PhoneList.Split(userList)) if (p != PhoneIds.Key(stored!)) had.Add(Short(p));
            // the whole list must fit the column
            using (var c = Cmd(con, PhoneColumnSize.Of(schema, "USER_JAG", column)))
            using (var rd = await c.ExecuteReaderAsync())
            {
                string? type = null; int len = 0;
                if (await rd.ReadAsync()) { type = rd.GetString(0); len = rd.IsDBNull(1) ? 0 : Convert.ToInt32(rd.GetValue(1)); }
                if (PhoneColumnSize.Problem(schema, "USER_JAG", column, type, len, userList, PhoneList.ColumnLength) is { } bad)
                { _status.Text = "Nothing changed."; MessageBox.Show(this, bad + "\n\nNothing was changed.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            }
            }

            var msg = $"Register phone {key}:\n\n" +
                      (_machineOnly ? "  user     any ERP user with access to this unit, with their own password\n" : $"  user     {erp}   ({schema}.USER_JAG.{column})\n") +
                      (_scope != null ? $"  machine  {mc.Code} - {mc.Desc}   ({mschema}.M_MACHINE, {Where()})\n" : "  machine  NONE: no usable M_MACHINE in the company schema.\n           While API 2's machine check is on, this phone cannot log in.\n") +
                      (had.Count > 0 ? $"\n{erp} keeps the other phone(s) ({string.Join(", ", had)}); this one is added." : "");
            if (_scope != null && !string.IsNullOrEmpty(mc.Phone) && !IsThisPhone(mc.Phone)) msg += $"\nMachine {mc.Code} has another phone ({Short(mc.Phone)}): it is replaced.";
            if (onMachines.Count > 0) msg += $"\nThis phone is taken off machine(s) {string.Join(", ", onMachines)}.";
            if (others.Count > 0) msg += $"\nThis phone is taken off user(s) {string.Join(", ", others)} (one user per phone).";
            if (MessageBox.Show(this, msg, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { _status.Text = "Nothing changed."; return; }

            using (var tx = con.BeginTransaction())
            {
                // a phone belongs to one user; each user's other phones stay
                foreach (var o in others) await SetAsync(con, tx, UserJagPhone.SetPhone(schema, column, o, await WithoutThisPhoneAsync(con, tx, schema, column, o, stored!)));
                if (!_machineOnly) await SetAsync(con, tx, UserJagPhone.SetPhone(schema, column, erp, userList));
                if (_scope != null)
                {
                    foreach (var o in onMachines) await SetAsync(con, tx, MachinePhone.SetPhone(mschema, _scope, o, null));
                    int n;
                    n = await SetAsync(con, tx, MachinePhone.SetPhone(mschema, _scope, mc.Code, stored));
                    if (n != 1)
                    {
                        tx.Rollback(); _status.Text = "Nothing changed.";
                        MessageBox.Show(this, $"Machine {mc.Code} was not found (or is not unique) for {Where()}. Nothing was changed.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }
                tx.Commit();
            }
            Done("Registered at client", _machineOnly ? "phone " + key : erp, (_scope != null ? $"machine {mc.Code}" : "no machine master") +
                 (onMachines.Count > 0 ? $", taken off machine(s) {string.Join(", ", onMachines)}" : "") +
                 (others.Count > 0 ? $", taken off user(s) {string.Join(", ", others)}" : ""));
            await LoadMachinesAsync();
        }
        catch (OracleException ex) when (RowLock.IsBusy(ex.Number))
        {
            _status.Text = "Nothing changed: the row is in use.";
            MessageBox.Show(this, "Nothing was changed: the user's or machine's row is being changed by someone else and is not committed yet " +
                "(often an UPDATE in SQL Developer).\n\nCommit or roll back there, then try again.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            _status.Text = "Nothing changed.";
            MessageBox.Show(this, "The client database could not be updated (nothing was changed):\n" + Ui.FirstLine(ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { UseWaitCursor = false; }
    }

    void Done(string what, string erp, string detail)
    {
        _status.Text = $"{what}: {erp}" + (detail == "" ? "." : $" ({detail}).");
        MessageBox.Show(this, $"{what}: {erp}" + (detail == "" ? "." : $"\n{detail}."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
