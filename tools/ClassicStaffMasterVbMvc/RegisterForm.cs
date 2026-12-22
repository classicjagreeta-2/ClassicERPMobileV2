using ClassicStaffMaster;
using Mobile.Common;
using Oracle.ManagedDataAccess.Client;

namespace ClassicStaffMasterVbMvc;

// Register at client, in one step: reads from the client's MOBILE_MASTER_CONFIG what API 2 checks there (LoginNeeds), asks for the ERP user only
// when that is needed, picks the machine by itself (MachineChoice), writes the phone and, before committing, runs API 2's own conditions on the
// result: what would be refused at login is rolled back here. The login and the Phone ID key stay in memory only.
public sealed class RegisterForm : Form
{
    // remembered while the program runs (not on disk), so several phones of one client can be registered in a row
    static string? s_host, s_service, s_user, s_setup, s_key; static int s_port;

    readonly ControlRow _phone;
    readonly Control _erpLabel;
    readonly TextBox _host = new(), _service = new(), _user = new(), _pass = new() { UseSystemPasswordChar = true };
    readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535 };
    readonly TextBox _setup = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 30 };
    readonly TextBox _key = new() { UseSystemPasswordChar = true, PlaceholderText = "DataApi__PhoneIdKey of this client's API 2" };
    readonly TextBox _erpUser = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 30, PlaceholderText = "this client allows one phone per ERP user" };
    readonly Button _register = new() { Text = "Register phone" }, _remove = new() { Text = "Remove phone" };
    readonly Button _deleteOnly = new() { Text = "Delete here only", Visible = false };
    // set when the window is opened by Delete: the other entries that carry the same Phone ID (their registration must stay)
    readonly List<ControlRow>? _sameId;
    readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(4, 4, 0, 0) };

    // a message for the person; nothing has been changed
    sealed class Stop : Exception { public Stop(string message) : base(message) { } }

    // connected = the database the program is connected to: the client database defaults to it (editable)
    public RegisterForm(ControlRow phone, Font font, SavedDatabase? connected = null, List<ControlRow>? deleteKeeping = null)
    {
        _phone = phone; _sameId = deleteKeeping;
        Text = $"Register at client - {phone.ClientName}"; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink; AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi; Font = font; Padding = new Padding(14, 12, 14, 12);

        if (connected != null) { _host.Text = connected.Host.Trim(); _port.Value = Math.Clamp(connected.Port, 1, 65535); _service.Text = connected.Service.Trim(); }
        else { _host.Text = s_host ?? phone.IpAddress; _port.Value = Math.Clamp(s_host != null ? s_port : phone.DatabasePort, 1, 65535); _service.Text = s_service ?? phone.DatabaseName; }
        _user.Text = connected?.User.Trim() ?? s_user ?? ""; _setup.Text = s_setup ?? "CLASSICNEW"; _key.Text = s_key ?? "";

        var t = Ui.Grid(400);
        Ui.Put(t, "Phone", new Label { Text = $"{phone.PhoneId}   ({phone.Mode}, {Where})", AutoSize = true, Padding = new Padding(0, 4, 0, 0) });
        Ui.Put(t, "Client DB host *", _host); Ui.Put(t, "Port *", _port); Ui.Put(t, "Service *", _service);
        Ui.Put(t, "DB user *", _user); Ui.Put(t, "DB password *", _pass);
        Ui.Put(t, "Setup schema *", _setup);
        Ui.Put(t, "Phone ID key *", _key);
        Ui.Put(t, "ERP user *", _erpUser); _erpLabel = t.Controls[t.Controls.Count - 2];   // Put adds the label, then the box
        ShowErpUser(false);   // shown only when this client turns out to need it
        Ui.Put(t, "Machine", new Label { Text = "chosen automatically (added if there is none)", AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(0, 4, 0, 0) });
        var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
        foreach (var b in new[] { _register, _remove, _deleteOnly, close }) Ui.Btn(b);
        var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 8, 0, 0) };
        bar.Controls.AddRange(new Control[] { _register, _remove, _deleteOnly, close });
        var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
        root.Controls.Add(t, 0, 0); root.Controls.Add(bar, 0, 1); root.Controls.Add(_status, 0, 2);
        Controls.Add(root); AcceptButton = _register; CancelButton = close;
        _status.Text = "Setup schema = where MOBILE_MASTER_CONFIG is. The password and the key are not saved.";

        _register.Click += async (_, _) => await RunAsync(RegisterAsync);
        if (_sameId == null) _remove.Click += async (_, _) => await RunAsync(RemoveAsync);
        else
        {
            Text = $"Delete phone - {phone.ClientName}"; _register.Visible = false; _deleteOnly.Visible = true; _remove.Text = "Remove and delete"; AcceptButton = null;
            _status.Text = "Removes the Phone ID at the client (USER_JAG, M_MACHINE, this entry's settings), then deletes the entry.";
            _remove.Click += async (_, _) => { if (await RunAsync(DeleteAtClientAsync)) DialogResult = DialogResult.OK; };
            _deleteOnly.Click += (_, _) =>
            {
                if (MessageBox.Show(this, "Delete the entry only?\n\nThe Phone ID STAYS at the client (USER_JAG, M_MACHINE).", Text, MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes) DialogResult = DialogResult.OK;
            };
        }
        FormClosing += (_, e) =>
        {
            if (!_register.Enabled) { e.Cancel = true; return; }   // a change is running: its result must be seen
            s_host = _host.Text.Trim(); s_port = (int)_port.Value; s_service = _service.Text.Trim(); s_user = _user.Text.Trim(); s_setup = _setup.Text.Trim(); s_key = _key.Text;
        };
    }

    void ShowErpUser(bool show)
    {
        _erpLabel.Visible = _erpUser.Visible = show;
    }

    string Where =>_phone.Mode == AppMode.MVC ? $"{_phone.Loca} / {_phone.Unit}" : _phone.Loca ?? "";

    // through the builder: a ; or quote in a password cannot change the connection
    public static string ConnectionString(string host, int port, string service, string user, string password) =>
        new OracleConnectionStringBuilder { UserID = user, Password = password, DataSource = $"//{host}:{port}/{service}", ConnectionTimeout = 20 }.ConnectionString;

    // ---------------------------------------------------------------- one action
    async Task<bool> RunAsync(Func<OracleConnection, LoginNeeds, Task<string?>> action)
    {
        _register.Enabled = _remove.Enabled = _deleteOnly.Enabled = false; UseWaitCursor = true;
        string? done = null, problem = null;
        try
        {
            if (new[] { _host, _service, _user }.Any(x => x.Text.Trim() == "") || _pass.Text == "") throw new Stop("Fill in the client database host, service, user and password.");
            var setup = _setup.Text.Trim();
            if (!Ident.IsValid(setup)) throw new Stop("Setup schema must be a plain Oracle name (e.g. CLASSICNEW).");
            var cs = ConnectionString(_host.Text.Trim(), (int)_port.Value, _service.Text.Trim(), _user.Text.Trim(), _pass.Text);
            _status.Text = "Reading what this client checks...";
            var bad = new List<string>();
            var items = await new ControlRepository(cs, setup + ".MOBILE_MASTER_CONFIG").LoadItems(_phone, onBad: bad.Add);
            var needs = LoginNeeds.From(items);
            if (needs.Problem != null) throw new Stop(needs.Problem + (bad.Count > 0 ? "\n\nRows that could not be used:\n" + string.Join("\n", bad) : ""));
            using var con = new OracleConnection(cs);
            await con.OpenAsync();
            done = await action(con, needs);
        }
        catch (Stop ex) { problem = ex.Message; }
        catch (InvalidOperationException ex) { problem = ex.Message; }
        catch (OracleException ex) when (RowLock.IsBusy(ex.Number))
        { problem = "The user's or machine's row is being changed by someone else and is not committed yet (often SQL Developer). Commit or roll back there, then try again."; }
        catch (Exception ex) { problem = Ui.FirstLine(ex.Message); }
        finally { _register.Enabled = _remove.Enabled = _deleteOnly.Enabled = true; UseWaitCursor = false; }
        _status.Text = done ?? "Nothing was changed.";
        if (problem != null) MessageBox.Show(this, "Nothing was changed.\n\n" + problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else if (done != null) MessageBox.Show(this, done, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return problem == null && done != null;
    }

    // returns what was done; null = the person answered No
    async Task<string?> RegisterAsync(OracleConnection con, LoginNeeds needs)
    {
        var login = needs.Login!; var erp = _erpUser.Text.Trim();
        if (needs.NothingToRegister)
            throw new Stop("This client does not check phones at its end (PhoneCheck=None): any ERP user can log in on any activated phone. Nothing to register.");
        if (needs.User && erp == "")
        { ActiveControl = _erpUser; throw new Stop("This client allows one phone per ERP user, so API 2 refuses the phone without one. Enter the ERP user.\n\n(With PhoneCheck=Machine, sql\\20_phone_check_by_machine.sql, no user is needed.)"); }
        if (erp != "" && await Count(con, UserGate.BuildUserExists(login, _phone, erp)) == 0)
            throw new Stop($"{erp} is not in USER_JAG, or has no role that may use the mobile app.");

        var msg = $"Register phone {_phone.PhoneKey} ({_phone.Mode}, {Where}):\n";
        string jag = MasterQuery.Schema(login, _phone), column = UserGate.PhoneColumn(login), userValue = "", userList = "";
        var otherUsers = new List<string>();
        if (needs.User)
        {
            userValue = Stored(UserGate.PhoneFormat(login));
            userList = PhoneList.Add(await WithoutThisPhone(con, jag, column, erp, userValue), userValue);
            await CheckColumn(con, jag, "USER_JAG", column, userList, PhoneList.ColumnLength);
            otherUsers = (await UsersWithPhone(con, jag, column, userValue)).Where(u => !u.Equals(erp, StringComparison.OrdinalIgnoreCase)).ToList();
            var others = PhoneList.Split(userList).Count - 1;
            msg += $"\n  ERP user:  {erp}";
            if (others > 0) msg += $"\n  {erp} keeps {others} other phone(s); this one is added.";
            if (otherUsers.Count > 0) msg += $"\n  Taken off user(s) {string.Join(", ", otherUsers)}.";
        }
        else msg += "\n  ERP user:  any user with access, with their own password";

        Machines? m = null; MachineRow? pick = null; var otherMachines = new List<string>();
        BuiltQuery? create = null;   // the machine to add, when this LOCA has none
        if (needs.OnMachine)
        {
            m = await ReadMachines(con, needs.Machine!);
            await CheckColumn(con, m.Schema, "M_MACHINE", "PHONE_ID", m.Value);
            (pick, var why) = MachineChoice.Pick(m.List, p => IsThisPhone(p, m.Value), Where);
            if (why != null) throw new Stop(why);
            if (pick == null)
            {
                (pick, create, var copied) = await PlanMachine(con, m, erp == "" ? "MOBILE" : erp);
                msg += $"\n  Machine:  NEW {pick.Code} - {pick.Name}   (this phone is not in M_MACHINE, so it is added)\n  {copied}";
            }
            else
            {
                otherMachines = m.List.Where(x => x.Code != pick.Code && IsThisPhone(x.Phone, m.Value)).Select(x => x.Code).Distinct().ToList();
                msg += $"\n  Machine:  {pick.Code} - {pick.Name}   ({(IsThisPhone(pick.Phone, m.Value) ? "this phone is already on it" : "free")})";
                if (otherMachines.Count > 0) msg += $"\n  Taken off machine(s) {string.Join(", ", otherMachines)}.";
            }
        }
        else msg += "\n  Machine:  not checked by this client";
        if (MessageBox.Show(this, msg + "\n\nContinue?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return null;

        _status.Text = "Saving...";
        using var tx = con.BeginTransaction();   // not committed (an error or a Stop below) = rolled back
        if (needs.User)
        {
            // a phone belongs to one user; each user's other phones stay
            foreach (var u in otherUsers) await Set(con, UserJagPhone.SetPhone(jag, column, u, await WithoutThisPhone(con, jag, column, u, userValue)));
            await Set(con, UserJagPhone.SetPhone(jag, column, erp, userList));
            if (await Count(con, UserGate.BuildStillRegistered(login, _phone, erp, userValue)) == 0)
                throw new Stop($"API 2 would still refuse this phone for {erp} (USER_JAG).");
        }
        if (m != null && pick != null)
        {
            if (create != null)
            {
                if ((await ListMachines(con, m.Schema, m.Scope)).Any(x => IsThisPhone(x.Phone, m.Value))) throw new Stop("This phone was added to M_MACHINE in the meantime. Try again.");
                if (await Execute(con, create) != 1) throw new Stop($"Machine {pick.Code} could not be added.");
            }
            else
            {
                foreach (var o in otherMachines) await Set(con, MachinePhone.SetPhone(m.Schema, m.Scope, o, null));
                var set = MachinePhone.SetPhone(m.Schema, m.Scope, pick.Code, m.Value);
                await Rows(con, RowLock.For(set));
                // locked now: did someone else take the machine since it was chosen?
                var now = (await ListMachines(con, m.Schema, m.Scope)).Where(x => x.Code == pick.Code).ToList();
                if (now.Count != 1 || !(string.IsNullOrWhiteSpace(now[0].Phone) || IsThisPhone(now[0].Phone, m.Value)))
                    throw new Stop($"Machine {pick.Code} was taken by another phone in the meantime. Try again.");
                if (await Execute(con, set) != 1) throw new Stop($"Machine {pick.Code} could not be updated.");
            }
            if (await Count(con, OnMachineQuery(needs.Machine!, m)) == 0)
                throw new Stop($"API 2 would still not find this phone on machine {pick.Code} for {Where}.");
        }
        tx.Commit();
        return $"Phone {_phone.PhoneKey} is registered" + (needs.User ? $" for {erp}" : "") + (pick != null ? $" on machine {pick.Code}" : "") + ". The user can now press Activate on the phone and log in.";
    }

    async Task<string?> RemoveAsync(OracleConnection con, LoginNeeds needs)
    {
        var login = needs.Login!; var users = new List<string>(); var machines = new List<string>(); Machines? m = null;
        string jag = MasterQuery.Schema(login, _phone), column = UserGate.PhoneColumn(login);
        if (needs.User) users = await UsersWithPhone(con, jag, column, Stored(UserGate.PhoneFormat(login)));
        if (needs.OnMachine)
        {
            m = await ReadMachines(con, needs.Machine!);
            machines = m.List.Where(x => IsThisPhone(x.Phone, m.Value)).Select(x => x.Code).Distinct().ToList();
        }
        if (users.Count + machines.Count == 0) throw new Stop($"Phone {_phone.PhoneKey} is not registered for {Where} (with this Phone ID key).");
        var from = string.Join(" and ", new[] { users.Count > 0 ? "user(s) " + string.Join(", ", users) : "", machines.Count > 0 ? "machine(s) " + string.Join(", ", machines) : "" }.Where(x => x != ""));
        if (MessageBox.Show(this, $"Take phone {_phone.PhoneKey} off {from}?\n\nThe phone is refused from its next call to API 2.", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return null;
        _status.Text = "Saving...";
        using var tx = con.BeginTransaction();
        var stored = needs.User ? Stored(UserGate.PhoneFormat(login)) : "";
        foreach (var u in users) await Set(con, UserJagPhone.SetPhone(jag, column, u, await WithoutThisPhone(con, jag, column, u, stored)));
        foreach (var c in machines) await Set(con, MachinePhone.SetPhone(m!.Schema, m.Scope, c, null));
        tx.Commit();
        return $"Phone {_phone.PhoneKey} is taken off {from}.";
    }

    // Delete: the Phone ID comes off USER_JAG and M_MACHINE (a machine this program added is deleted), and the settings made for this entry
    // are deleted. What another entry with the same Phone ID still needs stays.
    async Task<string?> DeleteAtClientAsync(OracleConnection con, LoginNeeds needs)
    {
        var login = needs.Login!; var setup = _setup.Text.Trim();
        string jag = MasterQuery.Schema(login, _phone), column = UserGate.PhoneColumn(login);
        var keepUsers = _sameId!.Count > 0;   // USER_JAG is one table for every company
        var keepMachines = _sameId.Any(o => Same(o.SchemaName, _phone.SchemaName) && Same(o.Loca, _phone.Loca) && Same(o.Unit, _phone.Unit));
        var users = keepUsers ? new List<string>() : await UsersWithPhone(con, jag, column, Stored(UserGate.PhoneFormat(login)));
        var machines = new List<string>(); Machines? m = null;
        if (needs.OnMachine && !keepMachines)
        {
            m = await ReadMachines(con, needs.Machine!);
            machines = m.List.Where(x => IsThisPhone(x.Phone, m.Value)).Select(x => x.Code).Distinct().ToList();
        }
        var settings = new BuiltQuery($"SELECT COUNT(*) FROM {setup}.MOBILE_MASTER_CONFIG WHERE CTRL_ID = :id", new() { ["id"] = _phone.CtrlId.ToString() });
        var own = await Count(con, settings);
        var msg = $"Delete phone {_phone.PhoneKey} of {_phone.ClientName} (Id {_phone.CtrlId}):\n";
        if (users.Count > 0) msg += $"\n  Taken off user(s) {string.Join(", ", users)}.";
        if (machines.Count > 0) msg += $"\n  Taken off machine(s) {string.Join(", ", machines)} (machines added by this program are deleted).";
        if (users.Count + machines.Count == 0) msg += "\n  The Phone ID was not found at the client. Check the Phone ID key and the database.";
        if (own > 0) msg += $"\n  {own} setting row(s) of this entry are deleted.";
        if (keepUsers) msg += $"\n  Kept where needed: entry {string.Join(", ", _sameId.Select(o => o.CtrlId))} has the same Phone ID.";
        msg += "\n\nThe entry itself is then deleted. This cannot be undone. Continue?";
        if (MessageBox.Show(this, msg, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return null;
        _status.Text = "Deleting...";
        using var tx = con.BeginTransaction();
        var storedValue = users.Count > 0 ? Stored(UserGate.PhoneFormat(login)) : "";
        foreach (var u in users) await Set(con, UserJagPhone.SetPhone(jag, column, u, await WithoutThisPhone(con, jag, column, u, storedValue)));
        foreach (var c in machines)
        {
            await Set(con, MachinePhone.SetPhone(m!.Schema, m.Scope, c, null));
            if (m.Columns.Contains("O_USER")) await Execute(con, NewMachine.Delete(m.Schema, m.Scope, c));
        }
        if (own > 0) await Execute(con, new BuiltQuery($"DELETE FROM {setup}.MOBILE_MASTER_CONFIG WHERE CTRL_ID = :id", settings.Binds));
        tx.Commit();
        return $"Phone {_phone.PhoneKey} is removed at the client. The entry is deleted next.";
    }

    static bool Same(string? a, string? b) => SavedDatabases.Same(a, b);

    // ---------------------------------------------------------------- phone values
    // the value API 2 looks for, in the format this client's setup says
    string Stored(string format)
    {
        if (!format.Equals("Plain", StringComparison.OrdinalIgnoreCase) && _key.Text.Trim().Length < PhoneIds.MinKeyLength)
        { ActiveControl = _key; throw new Stop($"Enter the client's Phone ID key ({PhoneIds.MinKeyLength}+ characters, the same as DataApi__PhoneIdKey on its API 2)."); }
        return PhoneIds.Stored(_phone.PhoneKey!, format, _key.Text.Trim());
    }

    // this phone, as stored or still in clear from before
    bool IsThisPhone(string? value, string stored) => PhoneIds.Key(value) is { Length: > 0 } k && (k == stored || k == _phone.PhoneKey);

    // the user's phones as kept in USER_JAG now (all rows of the user, comma separated), without this phone (stored or in clear); null = none left
    async Task<string?> WithoutThisPhone(OracleConnection con, string jag, string column, string user, string stored)
    {
        var all = PhoneList.Merge((await Rows(con, UserJagPhone.PhoneOf(jag, column, user))).Select(r => r[0]));
        return PhoneList.Join(all.Where(p => p != PhoneIds.Key(stored) && p != _phone.PhoneKey));
    }

    async Task<List<string>> UsersWithPhone(OracleConnection con, string jag, string column, string stored)
    {
        var users = new List<string>();
        foreach (var v in new[] { stored, _phone.PhoneKey! }.Distinct())
            users.AddRange((await Rows(con, UserJagPhone.UsersWithPhone(jag, column, v))).Where(r => r[0] != null).Select(r => r[0]!));
        return users.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---------------------------------------------------------------- machines
    sealed record Machines(string Schema, MachinePhone.Scope Scope, string Value, HashSet<string> Columns, List<MachineRow> List);

    async Task<Machines> ReadMachines(OracleConnection con, MasterItem item)
    {
        var schema = MasterQuery.Schema(item, _phone);
        var cols = (await Rows(con, new BuiltQuery("SELECT COLUMN_NAME FROM ALL_TAB_COLUMNS WHERE OWNER = UPPER(:o) AND TABLE_NAME = 'M_MACHINE'", new() { ["o"] = schema })))
            .Select(r => r[0]!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (new[] { "CODE", "MAC_DESC", "PHONE_ID" }.FirstOrDefault(c => !cols.Contains(c)) is { } missing)
            throw new Stop(cols.Count == 0 ? $"{schema}.M_MACHINE was not found (or this login may not read it)." : $"{schema}.M_MACHINE has no {missing} column.");
        if (_phone.Mode == AppMode.MVC && !cols.Contains("UNIT")) throw new Stop($"{schema}.M_MACHINE has no UNIT column, which an MVC phone needs.");
        if (cols.Contains("LOCA") && string.IsNullOrWhiteSpace(_phone.Loca)) throw new Stop("The phone has no LOCA: use Edit and fill it in.");
        var scope = MachinePhone.ScopeFor(_phone, cols.Contains("LOCA"), cols.Contains("UNIT"));
        return new(schema, scope, Stored(item.Opt("PhoneFormat", "Hmac")), cols, await ListMachines(con, schema, scope));
    }

    static async Task<List<MachineRow>> ListMachines(OracleConnection con, string schema, MachinePhone.Scope scope) =>
        (await Rows(con, MachinePhone.List(schema, scope))).Where(r => !string.IsNullOrEmpty(r[0])).Select(r => new MachineRow(r[0]!, r[1] ?? "", r[2])).ToList();

    // the new machine for a phone that is on none: its code, the INSERT, and what is copied from which machine (shown before saving)
    async Task<(MachineRow Machine, BuiltQuery Insert, string Copied)> PlanMachine(OracleConnection con, Machines m, string userName)
    {
        var table = m.Schema + ".M_MACHINE";
        var columns = (await Rows(con, new BuiltQuery("SELECT COLUMN_NAME, NULLABLE FROM ALL_TAB_COLUMNS WHERE OWNER = UPPER(:o) AND TABLE_NAME = 'M_MACHINE' ORDER BY COLUMN_ID", new() { ["o"] = m.Schema })))
            .Select(r => new NewMachine.Column(r[0]!, r[1] == "N")).ToList();
        // the pattern: a machine of the same LOCA (MVC: another unit), else one that already has a phone, else any
        var hasLoca = m.Columns.Contains("LOCA");
        var order = (hasLoca ? "CASE WHEN TRIM(LOCA) = :loca THEN 0 ELSE 1 END, " : "") + "CASE WHEN PHONE_ID IS NULL THEN 1 ELSE 0 END, CODE";
        var binds = new Dictionary<string, object?>(); if (hasLoca) binds["loca"] = _phone.Loca!.Trim();
        var pattern = (await Rows(con, new BuiltQuery($"SELECT * FROM (SELECT ROWIDTOCHAR(ROWID), TRIM(CODE){(hasLoca ? ", TRIM(LOCA)" : "")} FROM {table} ORDER BY {order}) WHERE ROWNUM = 1", binds))).FirstOrDefault();
        if (pattern == null) throw new Stop($"{table} is empty, so there is no machine to take the ERP fields from. Add the first machine in the ERP.");
        var code = NewMachine.NextCode((await Rows(con, new BuiltQuery($"SELECT CODE FROM {table}", new()))).Select(r => r[0]))
            ?? throw new Stop($"No free machine code MOB001-MOB999 in {table}.");
        var copied = $"ERP fields are copied from machine {pattern[1]}" + (hasLoca ? $" of LOCA {pattern[2]}." : ".");
        return (new MachineRow(code, NewMachine.Name(_phone.PhoneKey!), null), NewMachine.Insert(m.Schema, columns, _phone, code, m.Value, userName, pattern[0]!), copied);
    }

    // the machine check of API 2 (Program.cs, MachineCheck), with the same LOCA / UNIT / DOC_YEAR conditions
    BuiltQuery OnMachineQuery(MasterItem item, Machines m)
    {
        var binds = new Dictionary<string, object?> { ["dev"] = m.Value }; var sql = "";
        foreach (var (condition, values) in MasterQuery.Where(item, _phone, m.Columns))
        {
            sql += " AND " + condition;
            foreach (var (bind, value) in values) binds[bind] = value;
        }
        return new($"SELECT COUNT(*) FROM {m.Schema}.M_MACHINE WHERE UPPER(REPLACE(REPLACE(REPLACE(TRIM(PHONE_ID), ' ', ''), '-', ''), ':', '')) = :dev{sql}", binds);
    }

    // ---------------------------------------------------------------- database
    static async Task CheckColumn(OracleConnection con, string schema, string table, string column, string value, int fixLength = 100)
    {
        var r = (await Rows(con, PhoneColumnSize.Of(schema, table, column))).FirstOrDefault();
        if (PhoneColumnSize.Problem(schema, table, column, r?[0], int.TryParse(r?[1], out var n) ? n : 0, value, fixLength) is { } bad) throw new Stop(bad);
    }

    // a command on a connection with an open transaction runs in that transaction (ODP.NET)
    static OracleCommand Command(OracleConnection con, BuiltQuery q)
    {
        var c = con.CreateCommand(); c.BindByName = true; c.CommandText = q.Sql; c.CommandTimeout = 30;
        foreach (var (k, v) in q.Binds) c.Parameters.Add(k, OracleDbType.Varchar2).Value = v ?? DBNull.Value;
        return c;
    }

    static async Task<int> Execute(OracleConnection con, BuiltQuery q) { using var c = Command(con, q); return await c.ExecuteNonQueryAsync(); }
    static async Task<int> Count(OracleConnection con, BuiltQuery q) { using var c = Command(con, q); return Convert.ToInt32(await c.ExecuteScalarAsync()); }

    // an update whose rows are locked first with a short wait, so a row held by another session is reported instead of waited for
    static async Task Set(OracleConnection con, BuiltQuery update) { await Rows(con, RowLock.For(update)); await Execute(con, update); }

    static async Task<List<string?[]>> Rows(OracleConnection con, BuiltQuery q)
    {
        using var c = Command(con, q);
        using var rd = await c.ExecuteReaderAsync();
        var list = new List<string?[]>();
        while (await rd.ReadAsync()) list.Add(Enumerable.Range(0, rd.FieldCount).Select(i => rd.IsDBNull(i) ? null : rd.GetValue(i).ToString()).ToArray());
        return list;
    }
}
