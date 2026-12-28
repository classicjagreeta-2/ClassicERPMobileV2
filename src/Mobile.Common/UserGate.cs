namespace Mobile.Common;

// The two checks API 2 makes at the customer's end, after API 1 has accepted the phone and before it hands out its own token:
//   1. the ERP user is valid     -> the 'user-login' item   (USER_JAG: user column first, optional role filter)
//   2. the user's units          -> the 'user-schema-link' item (USER_SCHEMA_LINK: no rows = all units, rows = those units)
// Pure functions (no database) so they can be unit-tested. Only validated identifiers go into the SQL text; every value is a bind variable.
// A company whose item is missing or ACTIVE = 'N' simply skips that check (e.g. a company with no ERP users).
//
// user-login       column 1 = the user column; FILTER_COLUMN / FILTER_VALUES = allowed roles (e.g. USER_ROLE IN CL, SU).
// user-schema-link rows for the user, the phone's LOCA and the module (FILTER_COLUMN / FILTER_VALUES, MODULE_CODE GP). Agreed 08-Dec-2026:
//                  no rows = the user may use every unit; rows = only their UNITs (MVC: the phone's UNIT must be one of them).
//                  OPTIONS  UserColumn=USER_ORA  UnitColumn=UNIT  LocaColumn=LOCA (empty = no LOCA filter)
//                           AllowColumn=API_ALLOW;AllowValues=1  (the column that says "may use the mobile app").
// user-login OPTIONS for the phone login: PasswordColumn, PasswordFormat (PasswordCheck), PhoneColumn=PHONE_ID, PhoneFormat=Hmac,
//                  PhoneCheck=Machine (sql\20_phone_check_by_machine.sql: the phone is checked in M_MACHINE only, so one user can use several phones;
//                  not set = the phone must also be one of the user's own in PhoneColumn, which holds all the user's phones, comma separated).
public static class UserGate
{
    public const string UserLogin = "user-login", SchemaLink = "user-schema-link";

    static string Table(MasterItem m, ControlRow c) => MasterQuery.Schema(m, c) + "." + m.Table;

    static void AddFilter(MasterItem m, List<string> where, Dictionary<string, object?> binds)
    {
        if (m.FilterColumn == null || m.FilterValues.Count == 0) return;
        var names = new List<string>();
        for (var i = 0; i < m.FilterValues.Count; i++) { names.Add("UPPER(:f" + i + ")"); binds["f" + i] = m.FilterValues[i]; }
        where.Add($"UPPER(TRIM({m.FilterColumn})) IN ({string.Join(", ", names)})");
    }

    // 1. is this user in the customer's user table (and does it pass the role filter)?
    public static BuiltQuery BuildUserExists(MasterItem login, ControlRow row, string user)
    {
        MasterQuery.Validate(login, row);
        if (login.Columns.Count == 0) throw new InvalidOperationException(login.ItemKey + " has no user column");
        var binds = new Dictionary<string, object?> { ["u"] = user };
        var where = new List<string> { $"UPPER(TRIM({login.Columns[0]})) = UPPER(:u)" };
        AddFilter(login, where, binds);
        return new BuiltQuery($"SELECT COUNT(*) FROM {Table(login, row)} WHERE {string.Join(" AND ", where)}", binds);
    }

    // ---- phone login (user-login OPTIONS PasswordColumn / PasswordFormat / PhoneColumn / PhoneFormat) ----
    // The password is always checked like the ERP's own sign-in (ClassicERPCoreAPI UserService.Authenticate): USER_JAG.ACCESS_STR,
    // decoded with the key made from USER_ORA (PasswordCheck "ClassicErp"). Fixed on purpose: OPTIONS PasswordColumn / PasswordFormat
    // are ignored, so no setting can point it at another column (REMARKS and PASSWORD are never used).
    public const string ErpPasswordColumn = "ACCESS_STR", ErpPasswordFormat = "ClassicErp";
    public static string PasswordColumn(MasterItem login) => ErpPasswordColumn;
    public static string PasswordFormat(MasterItem login) => ErpPasswordFormat;
    public static string PhoneColumn(MasterItem login) => Ident.Need(login.Opt("PhoneColumn", "PHONE_ID"), "PhoneColumn of " + login.ItemKey);
    // true = any valid user on any phone that is on a machine (M_MACHINE); false = the phone must be the user's own in USER_JAG
    public static bool PhoneByMachine(MasterItem login) => login.Opt("PhoneCheck", "").Equals("Machine", StringComparison.OrdinalIgnoreCase);
    // true = no phone check at the client at all (PhoneCheck=None, agreed 22-Dec-2026): any valid ERP user (role, password, units) can log in on any
    // phone API 1 has activated; neither USER_JAG.PHONE_ID nor M_MACHINE is looked at (the 'machine' item must be off for the company).
    public static bool PhoneNotChecked(MasterItem login) => login.Opt("PhoneCheck", "").Equals("None", StringComparison.OrdinalIgnoreCase);
    public static string PhoneFormat(MasterItem login) => login.Opt("PhoneFormat", "Hmac");

    // What a phone may download of an item. The user list ('user-login', agreed 28-Dec-2026) is served, but never with a password or phone
    // value: those columns are dropped even when the settings list them (the server-side login still reads them itself). Other items: as set.
    public static MasterItem ForPhone(MasterItem m)
    {
        if (!m.ItemKey.Equals(UserLogin, StringComparison.OrdinalIgnoreCase)) return m;
        var secret = new[] { m.Opt("PasswordColumn", ""), m.Opt("PhoneColumn", ""), "PHONE_ID" };
        bool Safe(string column) => !Ident.LooksLikeCredential(column) && !secret.Contains(column.Trim(), StringComparer.OrdinalIgnoreCase);
        return new MasterItem
        {
            CfgId = m.CfgId, Mode = m.Mode, SeqNo = m.SeqNo, ItemKey = m.ItemKey, Description = m.Description, Op = m.Op,
            SchemaSource = m.SchemaSource, Table = m.Table, FilterColumn = m.FilterColumn, FilterValues = m.FilterValues,
            UnitFilter = m.UnitFilter, DocYearFilter = m.DocYearFilter, RequireListing = m.RequireListing, AllowClients = m.AllowClients,
            Options = m.Options,
            Columns = m.Columns.Where(Safe).ToList(),
            Aliases = m.Aliases.Where(a => Safe(a.Value)).ToDictionary(a => a.Key, a => a.Value)
        };
    }

    // a user list with nothing left to send after that is not served at all
    public static bool IsHiddenMaster(MasterItem m) => m.ItemKey.Equals(UserLogin, StringComparison.OrdinalIgnoreCase) &&
        ForPhone(m) is { Columns.Count: 0, Aliases.Count: 0 };

    // the stored password of the user (role filter applied); no row = unknown user. The password is only ever compared, never returned.
    public static BuiltQuery BuildPassword(MasterItem login, ControlRow row, string user)
    {
        MasterQuery.Validate(login, row);
        if (login.Columns.Count == 0) throw new InvalidOperationException(login.ItemKey + " has no user column");
        var pwd = PasswordColumn(login);
        var binds = new Dictionary<string, object?> { ["u"] = user };
        var where = new List<string> { $"UPPER(TRIM({login.Columns[0]})) = UPPER(:u)" };
        AddFilter(login, where, binds);
        // the user column as stored comes back too: the ClassicErp method makes its key from it
        return new BuiltQuery($"SELECT {pwd}, {login.Columns[0]} FROM {Table(login, row)} WHERE {string.Join(" AND ", where)}", binds);
    }

    // the users the phone is registered for in USER_JAG (phone column = stored value of this phone; no role filter): none = not registered
    public static BuiltQuery BuildPhoneUsers(MasterItem login, ControlRow row, string storedPhone)
    {
        MasterQuery.Validate(login, row);
        if (login.Columns.Count == 0) throw new InvalidOperationException(login.ItemKey + " has no user column");
        var col = PhoneColumn(login);
        return new BuiltQuery($"SELECT DISTINCT UPPER(TRIM({login.Columns[0]})) FROM {Table(login, row)} " +
                              $"WHERE {PhoneList.SqlHas(col)}",
            new Dictionary<string, object?> { ["ph"] = PhoneIds.Key(storedPhone) });
    }

    // every data call of a phone that logged in with POST /auth/login: the user is still in USER_JAG (role filter) AND this phone is still
    // registered for that user. One COUNT(*); 0 = refused.
    public static BuiltQuery BuildStillRegistered(MasterItem login, ControlRow row, string user, string storedPhone)
    {
        MasterQuery.Validate(login, row);
        if (login.Columns.Count == 0) throw new InvalidOperationException(login.ItemKey + " has no user column");
        var col = PhoneColumn(login);
        var binds = new Dictionary<string, object?> { ["u"] = user, ["ph"] = PhoneIds.Key(storedPhone) };
        var where = new List<string> { $"UPPER(TRIM({login.Columns[0]})) = UPPER(:u)", PhoneList.SqlHas(col) };
        AddFilter(login, where, binds);
        return new BuiltQuery($"SELECT COUNT(*) FROM {Table(login, row)} WHERE {string.Join(" AND ", where)}", binds);
    }

    // 2. the UNITs the user's link rows allow, for the phone's LOCA and the mobile module (agreed rule: no rows = all units).
    //    OPTIONS UnitColumn=UNIT, LocaColumn=LOCA (empty = no LOCA filter), UserColumn=USER_ORA, AllowColumn / AllowValues.
    public static BuiltQuery BuildUnits(MasterItem link, ControlRow row, string user)
    {
        MasterQuery.Validate(link, row);
        var unitCol = Ident.Need(link.Opt("UnitColumn", "UNIT"), "UnitColumn of " + link.ItemKey);
        var locaCol = link.Options.TryGetValue("LocaColumn", out var lc) ? lc.Trim() : "LOCA";
        var (where, binds) = LinkWhere(link, user);
        if (locaCol.Length > 0 && !string.IsNullOrWhiteSpace(row.Loca))
        {
            Ident.Need(locaCol, "LocaColumn of " + link.ItemKey);
            where.Add($"UPPER(TRIM({locaCol})) = UPPER(:loca)"); binds["loca"] = row.Loca.Trim();
        }
        return new BuiltQuery($"SELECT DISTINCT TRIM({unitCol}) FROM {Table(link, row)} WHERE {string.Join(" AND ", where)}", binds);
    }

    static (List<string> Where, Dictionary<string, object?> Binds) LinkWhere(MasterItem link, string user)
    {
        var userCol = link.Opt("UserColumn", "USER_ORA");
        Ident.Need(userCol, "UserColumn of " + link.ItemKey);
        var binds = new Dictionary<string, object?> { ["u"] = user };
        var where = new List<string> { $"UPPER(TRIM({userCol})) = UPPER(:u)" };
        AddFilter(link, where, binds);
        var allowCol = link.Opt("AllowColumn", "");
        if (allowCol.Length > 0)
        {
            Ident.Need(allowCol, "AllowColumn of " + link.ItemKey);
            var values = link.Opt("AllowValues", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (values.Length == 0) throw new InvalidOperationException(link.ItemKey + ": AllowColumn needs AllowValues");
            var names = new List<string>();
            for (var i = 0; i < values.Length; i++) { names.Add(":a" + i); binds["a" + i] = values[i]; }
            where.Add($"TRIM(TO_CHAR({allowCol})) IN ({string.Join(", ", names)})");
        }
        return (where, binds);
    }
}
