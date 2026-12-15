namespace Mobile.Common;

// VB companies: which schema holds each master, the way the VB ERP decides it (decided 15-Dec-2026).
//   MOBILE_CONTROL (schema of the phone's company) -> the company's control table (WAGES_CONTROL) -> its common schema (SCHEMA_COMMON).
//   A master the list table (MASTER_TABLE_LOCATION) names for the company's MAIN_UNIT is read from the common schema, any other from the
//   company's own schema. Whatever cannot be found falls back to the company's own schema, with a warning - never to another company's.
// Nothing is fixed in the code: the tables and columns come from the item 'control' of MOBILE_MASTER_CONFIG:
//   SCHEMA_SOURCE + TABLE_NAME = the control table; OPTIONS =
//     CompanyColumn    column holding the company schema            CommonColumn     column holding the common schema
//     MainUnitColumn   column holding the main unit (optional; used only when MOBILE_CONTROL.MAIN_UNIT is blank, or to pick among several rows)
//     ListTable        the list of shared tables                    ListSchema       its schema (optional; blank = the control table's)
//     ListUnitColumn   its main unit column                         ListTableColumn  its table name column
// No CompanyColumn / CommonColumn / List... options = the lookup is off: everything is read from the company's own schema.
public record CompanySchemaSetup(string ControlTable, string CompanyColumn, string CommonColumn, string? MainUnitColumn,
    string ListTable, string ListUnitColumn, string ListTableColumn)
{
    public const string ItemKey = "control";
    static readonly string[] Needed = { "CompanyColumn", "CommonColumn", "ListTable", "ListUnitColumn", "ListTableColumn" };
    static readonly string[] All = Needed.Concat(new[] { "MainUnitColumn", "ListSchema" }).ToArray();

    // null = switched off. Throws InvalidOperationException (naming the option) when it is only half filled in or a name is not valid.
    public static CompanySchemaSetup? From(MasterItem? control, ControlRow c)
    {
        if (control == null || control.Op != OpType.Control || c.Mode != AppMode.VB || All.All(o => control.Opt(o, "") == "")) return null;
        string Name(string o) => Ident.Need(control.Opt(o, ""), $"option {o} of {control.ItemKey}").ToUpperInvariant();
        foreach (var o in Needed) Name(o);
        var schema = Ident.Need(MasterQuery.Schema(control, c), "schema of " + control.ItemKey);
        var listSchema = control.Opt("ListSchema", "") == "" ? schema : Name("ListSchema");
        return new($"{schema}.{Ident.Need(control.Table, "table of " + control.ItemKey)}", Name("CompanyColumn"), Name("CommonColumn"),
            control.Opt("MainUnitColumn", "") == "" ? null : Name("MainUnitColumn"), $"{listSchema}.{Name("ListTable")}", Name("ListUnitColumn"), Name("ListTableColumn"));
    }

    public BuiltQuery ControlQuery(string company) => new(
        $"SELECT DISTINCT TRIM({CommonColumn}), {(MainUnitColumn == null ? "NULL" : $"TRIM({MainUnitColumn})")} FROM {ControlTable} WHERE UPPER(TRIM({CompanyColumn})) = UPPER(:company)",
        new() { ["company"] = company.Trim() });

    public BuiltQuery ListQuery(string mainUnit) => new(
        $"SELECT DISTINCT UPPER(TRIM({ListTableColumn})) FROM {ListTable} WHERE UPPER(TRIM({ListUnitColumn})) = UPPER(:unit)",
        new() { ["unit"] = mainUnit.Trim() });

    public static BuiltQuery SchemaExistsQuery(string schema) => new("SELECT COUNT(*) FROM ALL_USERS WHERE USERNAME = :s", new() { ["s"] = schema });
}

public static class CompanySchemas
{
    // The common schema and main unit of a company from its control rows. Common null = read everything from the own schema; Why says the reason.
    public static (string? Common, string? MainUnit, string? Why) Choose(IEnumerable<(string? Common, string? MainUnit)> controlRows, ControlRow c)
    {
        static string N(string? s) => (s ?? "").Trim().ToUpperInvariant();
        var rows = controlRows.Select(r => (Common: N(r.Common), Unit: N(r.MainUnit))).ToList();
        if (rows.Count == 0) return (null, null, "the company schema is not in the control table");
        var unit = N(c.MainUnit);
        if (unit != "" && rows.Any(r => r.Unit == unit)) rows = rows.Where(r => r.Unit == unit).ToList();
        if (unit == "")
        {
            var units = rows.Select(r => r.Unit).Where(u => u != "").Distinct().ToList();
            if (units.Count > 1) return (null, null, "the control table has more than one main unit for the company: fill in MAIN_UNIT on the phone's row");
            unit = units.FirstOrDefault() ?? "";
        }
        var commons = rows.Select(r => r.Common).Where(s => s != "").Distinct().ToList();
        if (commons.Count == 0) return (null, unit, null);                                     // no common schema: normal, nothing is shared
        if (commons.Count > 1) return (null, unit, "the control table has more than one common schema for the company");
        if (commons[0] == N(c.SchemaName)) return (null, unit, null);                          // the company is its own common schema
        if (!Ident.IsValid(commons[0])) return (null, unit, $"the common schema '{commons[0]}' is not a valid name");
        return unit == "" ? (null, null, "the company has no main unit") : (commons[0], unit, null);
    }

    // Is this master looked up in the list? Only masters of the company's own schema (SCHEMA_SOURCE blank) with REQUIRE_LISTING = Y.
    public static bool LooksUp(MasterItem m) => m.RequireListing && m.Op == OpType.Read && string.IsNullOrWhiteSpace(m.SchemaSource);

    // points the shared masters at the common schema; every later call (read, count, checks, updates) then uses it. Returns their keys.
    public static List<string> Apply(IEnumerable<MasterItem> items, string common, ISet<string> listed)
    {
        var moved = new List<string>();
        foreach (var m in items.Where(m => LooksUp(m) && listed.Contains(m.Table.Trim().ToUpperInvariant()))) { m.SchemaSource = common; moved.Add(m.ItemKey); }
        return moved;
    }
}
