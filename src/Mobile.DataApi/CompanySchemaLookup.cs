using Mobile.Common;
using Oracle.ManagedDataAccess.Client;

namespace Mobile.DataApi;

// Runs the lookup of CompanySchemas on the client database, right after the company's items are loaded (so once a minute per phone, cached).
// A wrong setup or a missing table / column / grant is logged and the own schema is used; any other database error is passed on.
public static class CompanySchemaLookup
{
    public static async Task Run(ControlRow row, List<MasterItem> items, Func<ControlRow, OracleConnection> open, ILogger log, CancellationToken ct)
    {
        void Own(string why) => log.LogWarning("Control {Id}: masters are read from the company's own schema {Schema}: {Why}", row.CtrlId, row.SchemaName, why);
        try
        {
            var control = items.FirstOrDefault(i => i.ItemKey.Equals(CompanySchemaSetup.ItemKey, StringComparison.OrdinalIgnoreCase));
            var setup = CompanySchemaSetup.From(control, row);
            if (setup == null || !items.Any(CompanySchemas.LooksUp)) return;
            using var con = open(row); await con.OpenAsync(ct);
            var controlRows = (await Rows(con, setup.ControlQuery(row.SchemaName), ct)).Select(r => (r[0], r[1]));
            var (common, unit, why) = CompanySchemas.Choose(controlRows, row);
            if (common == null) { if (why != null) Own(why); return; }
            if ((await Rows(con, CompanySchemaSetup.SchemaExistsQuery(common), ct))[0][0] == "0") { Own($"the common schema {common} does not exist"); return; }
            var listed = (await Rows(con, setup.ListQuery(unit!), ct)).Where(r => r[0] != null).Select(r => r[0]!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var moved = CompanySchemas.Apply(items, common, listed);
            log.LogInformation("Control {Id}: main unit {Unit}, read from {Common}: {Keys}; the rest from {Own}", row.CtrlId, unit, common, string.Join(", ", moved), row.SchemaName);
        }
        catch (InvalidOperationException ex) when (ex is not ObjectDisposedException) { Own(ex.Message); }
        catch (OracleException ex) when (ex.Number is 942 or 904 or 1031) { Own($"ORA-{ex.Number:00000} on the control / list table (missing table, column or grant)"); }
    }

    static async Task<List<string?[]>> Rows(OracleConnection con, BuiltQuery q, CancellationToken ct)
    {
        using var c = con.CreateCommand(); c.BindByName = true; c.CommandText = q.Sql;
        foreach (var (k, v) in q.Binds) c.Parameters.Add(k, OracleDbType.Varchar2).Value = v ?? DBNull.Value;
        using var rd = await c.ExecuteReaderAsync(ct);
        var list = new List<string?[]>();
        while (await rd.ReadAsync(ct)) list.Add(Enumerable.Range(0, rd.FieldCount).Select(i => rd.IsDBNull(i) ? null : rd.GetValue(i).ToString()).ToArray());
        return list;
    }
}
