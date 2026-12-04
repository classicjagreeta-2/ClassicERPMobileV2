namespace Mobile.Common;

// The two checks API 2 makes at the customer's end, after API 1 has accepted the phone and before it hands out its own token:
//   1. the ERP user is valid     -> the 'user-login' item   (USER_JAG: user column first, optional role filter)
//   2. the user has access here  -> the 'user-schema-link' item (USER_SCHEMA_LINK: a row for this user, for this company's LOCA / UNIT)
// Pure functions (no database) so they can be unit-tested. Only validated identifiers go into the SQL text; every value is a bind variable.
// A company whose item is missing or ACTIVE = 'N' simply skips that check (e.g. a company with no ERP users).
//
// user-login       column 1 = the user column; FILTER_COLUMN / FILTER_VALUES = allowed roles (e.g. USER_ROLE IN CL, SU).
// user-schema-link UNIT_FILTER = Y  -> the row must be for the company's LOCA (and UNIT in MVC);  FILTER_COLUMN / FILTER_VALUES = module (MODULE_CODE GP).
//                  OPTIONS  UserColumn=USER_ORA (default)   AllowColumn=API_ALLOW;AllowValues=1  (the column that says "may use the mobile app").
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

    // 2. does this user have a link row for this company (LOCA / UNIT, module, "allowed" column)?
    public static BuiltQuery BuildAccess(MasterItem link, ControlRow row, string user, ISet<string>? tableColumns = null)
    {
        MasterQuery.Validate(link, row);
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
        foreach (var (col, bind, value) in MasterQuery.Scope(link, row, tableColumns)) { where.Add($"{col} = :{bind}"); binds[bind] = value; }
        return new BuiltQuery($"SELECT COUNT(*) FROM {Table(link, row)} WHERE {string.Join(" AND ", where)}", binds);
    }
}
