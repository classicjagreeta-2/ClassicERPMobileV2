using Mobile.Common;

namespace ClassicStaffMasterVbMvc;

// The rules of this program, without screen or database so they can be unit-tested (tests\Mobile.Tests\StaffRulesTests.cs).

// One database the program can connect to (MOBILE_CONTROL is read there). The password is typed each time and never kept.
public class SavedDatabase
{
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 1521;
    public string Service { get; set; } = "";
    public string User { get; set; } = "";

    public override string ToString() => $"{User}@{Host}:{Port}/{Service}";

    // null = fine, otherwise what is wrong
    public string? Problem()
    {
        static bool Ok(string s) => s.Length > 0 && s.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-');
        if (Name.Trim() == "") return "Give the database a name.";
        if (!Ok(Host.Trim())) return "Host: an IP address or host name.";
        if (Port is < 1 or > 65535) return "Port must be 1-65535.";
        if (!Ok(Service.Trim())) return "Service: the Oracle service name (letters, digits, . _ -).";
        if (!Ident.IsValid(User.Trim())) return "User: an Oracle user name (e.g. CLASSICNEW).";
        return null;
    }
}

public static class SavedDatabases
{
    // the two databases offered the first time; more can be added in the Choose database window
    public static List<SavedDatabase> Defaults() => new()
    {
        new() { Name = "CLASSICDEV", Host = "103.234.116.64", Port = 1521, Service = "CLASSICDEV", User = "CLASSICNEW" },
        new() { Name = "VSPLCLIENT", Host = "103.234.116.64", Port = 1521, Service = "VSPLCLIENT", User = "CLASSICNEW" },
    };

    // the list as read from settings.json: unusable rows and repeated names dropped; nothing usable = the defaults.
    // old = the single database of the first version of the file, kept when its name is not in the list yet.
    public static List<SavedDatabase> Normalize(IEnumerable<SavedDatabase>? saved, SavedDatabase? old = null)
    {
        var list = (saved ?? Enumerable.Empty<SavedDatabase>()).Where(d => d != null && d.Problem() == null).ToList();
        if (list.Count == 0) list = Defaults();
        if (old != null && old.Problem() == null && !list.Any(d => Same(d.Name, old.Name))) list.Insert(0, old);
        return list.GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    public static bool Same(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
}

// Technology (VB / MVC) has no column of its own: API 1 and API 2 read it from MOBILE_CONTROL.UNIT (blank = VB, filled = MVC).
public static class Technology
{
    // sets UNIT so that API 1 / API 2 see the chosen technology; null = fine, otherwise what is missing
    public static string? Apply(ControlRow row, AppMode? chosen)
    {
        if (chosen == null) return "Choose the Technology: VB or MVC.";
        if (chosen == AppMode.VB) { row.Unit = null; return null; }
        return string.IsNullOrWhiteSpace(row.Unit) ? "MVC needs the Unit." : null;
    }
}

// What API 2 will check at login for this phone's company, from the client's own MOBILE_MASTER_CONFIG (the same rows API 2 reads):
//   'machine' item on (CONTROL)            -> the phone must be on a machine
//   user-login without PhoneCheck=Machine  -> the phone must be registered for one ERP user
//   user-login with PhoneCheck=None        -> no phone check at the client (any ERP user, any activated phone); 'machine' item must be off
public record LoginNeeds(MasterItem? Login, MasterItem? Machine, string? Problem)
{
    public bool User => Login != null && !UserGate.PhoneByMachine(Login) && !UserGate.PhoneNotChecked(Login);
    // PhoneCheck=None and no machine item: API 2 checks no phone at the client, so there is nothing to register
    public bool NothingToRegister => !User && !OnMachine;
    public bool OnMachine => Machine != null;

    public static LoginNeeds From(IReadOnlyCollection<MasterItem> items)
    {
        MasterItem? Item(string key) => items.FirstOrDefault(i => i.ItemKey.Equals(key, StringComparison.OrdinalIgnoreCase));
        static bool Is(string? a, string b) => b.Equals(a, StringComparison.OrdinalIgnoreCase);
        var login = Item(UserGate.UserLogin);
        var machine = Item("machine") is { Op: OpType.Control } m ? m : null;
        string? why = null;
        if (login == null || login.Columns.Count == 0)
            why = "Phone login is not set up in this database: the 'user-login' item of MOBILE_MASTER_CONFIG is missing or off (sql\\15_client_phone_login.sql).";
        else if (UserGate.PhoneByMachine(login) && machine == null)
            why = "This database checks phones by machine (PhoneCheck=Machine), but its 'machine' item is missing or off, so API 2 refuses every login (sql\\07_machine_check.sql).";
        else if (!Is(login.Table, "USER_JAG") || !Is(login.Columns[0], "USER_ORA"))
            why = $"This program knows USER_JAG.USER_ORA only; this database uses {login.Table}.{login.Columns[0]}.";
        else if (machine != null && (!Is(machine.Table, "M_MACHINE") || !Is(machine.Columns.ElementAtOrDefault(0) ?? "PHONE_ID", "PHONE_ID") ||
                                     !Is(machine.Columns.ElementAtOrDefault(1) ?? "CODE", "CODE")))
            why = $"This program knows M_MACHINE (PHONE_ID, CODE) only; this database uses {machine.Table} ({string.Join(", ", machine.Columns)}).";
        return new(login, machine, why);
    }
}

public record MachineRow(string Code, string Name, string? Phone);

// The machine is chosen here, so nobody has to load and pick one (agreed 21-Dec-2026): the machine that already has this phone, otherwise a
// machine this program added earlier (MOB...) that has no phone any more, otherwise (null, null) = a new one is added. The ERP's own machines
// are not taken for a new phone.
public static class MachineChoice
{
    public static (MachineRow? Machine, string? Error) Pick(IReadOnlyList<MachineRow> machines, Func<string?, bool> isThisPhone, string where)
    {
        // a code that is there twice cannot be updated safely: the phone would end up on two rows
        bool Single(MachineRow m) => machines.Count(x => x.Code.Equals(m.Code, StringComparison.OrdinalIgnoreCase)) == 1;
        var own = machines.Where(m => isThisPhone(m.Phone)).ToList();
        if (own.Count > 0)
            return own.FirstOrDefault(Single) is { } mine ? (mine, null)
                : (null, $"This phone is already in M_MACHINE for {where}, on code {own[0].Code}, which is there more than once. Correct it in the ERP.");
        return (machines.FirstOrDefault(m => Single(m) && string.IsNullOrWhiteSpace(m.Phone) && m.Code.StartsWith("MOB", StringComparison.OrdinalIgnoreCase)), null);
    }
}

// A phone that is on no machine of its LOCA (+ UNIT) gets one here (agreed 21-Dec-2026). Another machine of the same table is the pattern for what only the
// ERP knows (GLOCA, TAG, PTYPE, SCHEMA_TYPE and any other field that may not be empty), the same way as sql\test\07_jst_dewn_machine.sql.
public static class NewMachine
{
    public record Column(string Name, bool Required);

    static readonly string[] FromPattern = { "GLOCA", "TAG", "PTYPE", "SCHEMA_TYPE" };

    // MOB001, MOB002, ... : the first code no machine of the table has; null = all taken
    public static string? NextCode(IEnumerable<string?> used)
    {
        var taken = used.Select(c => (c ?? "").Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Enumerable.Range(1, 999).Select(n => $"MOB{n:000}").FirstOrDefault(c => !taken.Contains(c));
    }

    // only a machine this program added (code MOB..., O_USER MOBILE) and only when it has no phone; the ERP's own machines stay
    public static BuiltQuery Delete(string schema, MachinePhone.Scope scope, string code)
    {
        var binds = new Dictionary<string, object?> { ["code"] = code }; var where = "";
        if (scope.Loca != null) { where += " AND TRIM(LOCA) = :loca"; binds["loca"] = scope.Loca; }
        if (scope.Unit != null) { where += " AND TRIM(UNIT) = :unit"; binds["unit"] = scope.Unit; }
        return new($"DELETE FROM {Ident.Need(schema, "schema")}.M_MACHINE WHERE TRIM(CODE) = :code{where} AND CODE LIKE 'MOB%' AND TRIM(O_USER) = 'MOBILE' AND PHONE_ID IS NULL", binds);
    }

    public static string Name(string phoneKey) => phoneKey.Length >= 8 ? $"MOBILE {phoneKey[..4]}-{phoneKey[^4..]}" : $"MOBILE {phoneKey}";

    // one INSERT that reads the pattern row (:src = its ROWID), so copied values keep their own types
    public static BuiltQuery Insert(string schema, IReadOnlyList<Column> columns, ControlRow phone, string code, string phoneValue, string userName, string patternRowId)
    {
        var table = Ident.Need(schema, "schema") + ".M_MACHINE";
        var names = new List<string>(); var values = new List<string>(); var binds = new Dictionary<string, object?> { ["src"] = patternRowId };
        var has = columns.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        void Put(string column, string sql, string? bind = null, string? value = null)
        {
            if (!has.Contains(column)) return;
            names.Add(column); values.Add(sql);
            if (bind != null) binds[bind] = value;
        }
        Put("ID", "0");   // the table's insert trigger gives the number
        Put("LOCA", ":loca", "loca", phone.Loca?.Trim());
        if (phone.Mode == AppMode.MVC) Put("UNIT", ":unit", "unit", phone.Unit?.Trim());
        Put("CODE", ":code", "code", code);
        Put("MAC_DESC", ":descr", "descr", Name(phone.PhoneKey!));
        Put("PHONE_ID", ":ph", "ph", phoneValue);
        if (!string.IsNullOrWhiteSpace(phone.EffectiveDocYear)) Put("DOC_YEAR", ":docyear", "docyear", phone.EffectiveDocYear);
        Put("U_NAME", ":uname", "uname", userName);
        Put("U_ENTDT", "SYSDATE");
        Put("O_USER", "'MOBILE'");
        Put("T_ID", "'MOBILE'");
        foreach (var c in columns.Where(c => (c.Required || FromPattern.Contains(c.Name, StringComparer.OrdinalIgnoreCase)) && !names.Contains(c.Name, StringComparer.OrdinalIgnoreCase)))
        {
            var name = Ident.Need(c.Name, "column");
            names.Add(name); values.Add(name);
        }
        return new($"INSERT INTO {table} ({string.Join(", ", names)}) SELECT {string.Join(", ", values)} FROM {table} WHERE ROWID = CHARTOROWID(:src)", binds);
    }
}
