namespace Mobile.Common;

public record BuiltQuery(string Sql, Dictionary<string, object?> Binds);

// Builds the SELECT for one READ item. Pure function (no database) so it can be unit-tested.
// Only validated identifiers go into the text; every value is a bind variable.
public static class MasterQuery
{
    public static string Schema(MasterItem m, ControlRow c) => string.IsNullOrWhiteSpace(m.SchemaSource) ? c.SchemaName : m.SchemaSource.Trim().ToUpperInvariant();

    public static void Validate(MasterItem m, ControlRow? c = null)
    {
        Ident.Need(m.Table, "table of " + m.ItemKey);
        if (c != null) Ident.Need(Schema(m, c), "schema of " + m.ItemKey);
        foreach (var col in m.Columns)
        {
            Ident.Need(col, $"column {col} of {m.ItemKey}");
            if (Ident.LooksLikeCredential(col)) throw new InvalidOperationException($"column {col} of {m.ItemKey} looks like a credential");
        }
        foreach (var (name, src) in m.Aliases)
        {
            Ident.Need(name, $"alias {name} of {m.ItemKey}");
            Ident.Need(src, $"alias source {src} of {m.ItemKey}");
            if (Ident.LooksLikeCredential(src)) throw new InvalidOperationException($"alias of {m.ItemKey} reads credential column {src}");
        }
        if (m.FilterColumn != null) Ident.Need(m.FilterColumn, "filter column of " + m.ItemKey);
        if (m.UpdateKeyColumn != null) Ident.Need(m.UpdateKeyColumn, "update key of " + m.ItemKey);
        if (m.UpdateColumn != null)
        {
            Ident.Need(m.UpdateColumn, "update column of " + m.ItemKey);
            if (Ident.LooksLikeCredential(m.UpdateColumn)) throw new InvalidOperationException("update column looks like a credential");
        }
    }

    // The LOCA / UNIT / DOC_YEAR conditions of one item for this company; values always come from the control row, never from the phone.
    //   item's UNIT_FILTER off -> none.
    //   MVC (UNIT filled): LOCA + UNIT (+ DOC_YEAR when DOC_YEAR_FILTER and the table has DOC_YEAR) - a missing LOCA / UNIT is a
    //                      configuration error; a table without DOC_YEAR (M_SHIFT) is read without the year.
    //   VB  (UNIT blank) : LOCA       (+ DOC_YEAR when DOC_YEAR_FILTER) - only the columns the table has (tableColumns), so a VB schema
    //                      without DOC_YEAR still works (its year is the schema itself).
    public static List<(string Column, string Bind, string Value)> Scope(MasterItem m, ControlRow c, ISet<string>? tableColumns = null)
    {
        var s = new List<(string, string, string)>();
        if (!m.UnitFilter) return s;
        var mvc = c.Mode == AppMode.MVC;
        if (string.IsNullOrWhiteSpace(c.Loca) || (mvc && string.IsNullOrWhiteSpace(c.Unit)))
            throw new InvalidOperationException(m.ItemKey + (mvc ? " needs LOCA and UNIT" : " needs LOCA") + " on the control row");
        bool Has(string col) => mvc || tableColumns == null || tableColumns.Contains(col);
        // a non-empty set = the table was found; an empty set (synonym, no grant) is not judged and every condition is kept
        var known = tableColumns is { Count: > 0 };
        // MVC never drops LOCA / UNIT: a missing one is named here instead of failing in Oracle as a bare ORA-00904
        if (mvc && known)
            foreach (var need in new[] { "LOCA", "UNIT" })
                if (!tableColumns!.Contains(need))
                    throw new InvalidOperationException($"{m.ItemKey}: table {m.Table} has no {need} column (set UNIT_FILTER = 'N' for this item, or add the column)");
        // DOC_YEAR only where the table has it, in MVC too: masters such as M_SHIFT have no year and are read without one
        bool HasYear() => mvc ? !known || tableColumns!.Contains("DOC_YEAR") : Has("DOC_YEAR");
        if (Has("LOCA")) s.Add(("LOCA", "loca", c.Loca!.Trim()));
        if (mvc) s.Add(("UNIT", "unit", c.Unit!.Trim()));
        if (m.DocYearFilter && HasYear())
        {
            if (string.IsNullOrWhiteSpace(c.EffectiveDocYear)) throw new InvalidOperationException(m.ItemKey + " needs DOC_YEAR on the control row");
            s.Add(("DOC_YEAR", "docyear", c.EffectiveDocYear!));
        }
        return s;
    }

    // Scope() as WHERE conditions. LOCA = :loca becomes LOCA IN (:loca, :loca1, ...) when the item covers several estates (Estates.Of).
    // For reading and finding rows only: an INSERT gets ONE LOCA (Ctx.AddScopeColumns).
    public static List<(string Condition, List<(string Bind, string Value)> Values)> Where(MasterItem m, ControlRow c, ISet<string>? tableColumns = null)
    {
        var estates = Estates.Of(m, c);
        return Scope(m, c, tableColumns).Select(s =>
        {
            if (s.Column != "LOCA" || estates.Count == 0) return ($"{s.Column} = :{s.Bind}", new List<(string, string)> { (s.Bind, s.Value) });
            var values = estates.Select((e, i) => (i == 0 ? s.Bind : s.Bind + i, e)).ToList();
            return ($"LOCA IN ({string.Join(", ", values.Select(v => ":" + v.Item1))})", values);
        }).ToList();
    }

    // alsoReturn: LOCA / UNIT columns the table has (Ctx.LocaUnitColumns); every master row carries them, added after COLUMN_LIST when
    // the setup does not list them already
    public static BuiltQuery BuildSelect(MasterItem m, ControlRow c, ISet<string>? tableColumns = null, IEnumerable<string>? alsoReturn = null)
    {
        Validate(m, c);
        if (m.Op != OpType.Read) throw new InvalidOperationException(m.ItemKey + " is not a READ item");
        var binds = new Dictionary<string, object?>();
        var cols = m.Columns.Concat(m.Aliases.Select(a => $"{a.Value} AS {a.Key}")).ToList();
        foreach (var x in alsoReturn ?? Array.Empty<string>())
            if (x is "LOCA" or "UNIT" && !m.Columns.Contains(x, StringComparer.OrdinalIgnoreCase) && !m.Aliases.ContainsKey(x)) cols.Add(x);
        if (cols.Count == 0) throw new InvalidOperationException(m.ItemKey + " has no columns");
        var sql = $"SELECT {string.Join(", ", cols)} FROM {Schema(m, c)}.{m.Table}";
        var where = new List<string>();
        if (m.FilterColumn != null && m.FilterValues.Count > 0)
        {
            var names = new List<string>();
            for (var i = 0; i < m.FilterValues.Count; i++) { names.Add("UPPER(:f" + i + ")"); binds["f" + i] = m.FilterValues[i]; }
            where.Add($"UPPER(TRIM({m.FilterColumn})) IN ({string.Join(", ", names)})");
        }
        foreach (var (cond, values) in Where(m, c, tableColumns))   // MVC: LOCA+UNIT(+year); VB: LOCA(+year), or LOCA IN (...) with OPTIONS Locas
        {
            where.Add(cond);
            foreach (var (bind, val) in values) binds[bind] = val;
        }
        if (where.Count > 0) sql += " WHERE " + string.Join(" AND ", where);
        return new BuiltQuery(sql, binds);
    }

    // Paging for big masters (GET /masters/{key}?offset=&limit=). Rows are ordered by ROWID, so pages are stable and never overlap
    // or skip a row while the table is unchanged. ROWNUM form (not OFFSET/FETCH) so it also runs on Oracle 11g customer databases.
    // The extra column is named RN__ and is left out of the reply by the caller.
    public const int MaxPageSize = 20000;
    public const string PageRowColumn = "RN__";

    public static BuiltQuery BuildPage(BuiltQuery q, int offset, int limit)
    {
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset), "offset must be 0 or more");
        if (limit is < 1 or > MaxPageSize) throw new ArgumentOutOfRangeException(nameof(limit), $"limit must be 1 to {MaxPageSize}");
        var binds = new Dictionary<string, object?>(q.Binds) { ["pg_lo"] = offset, ["pg_hi"] = (long)offset + limit };
        var sql = $"SELECT * FROM (SELECT q__.*, ROWNUM {PageRowColumn} FROM ({q.Sql} ORDER BY ROWID) q__ WHERE ROWNUM <= :pg_hi) WHERE {PageRowColumn} > :pg_lo";
        return new BuiltQuery(sql, binds);
    }

    // the number of rows the whole master has for this company (sent with a paged reply, so the phone knows how many pages to fetch)
    public static BuiltQuery BuildCount(BuiltQuery q) => new($"SELECT COUNT(*) FROM ({q.Sql})", new Dictionary<string, object?>(q.Binds));
}
