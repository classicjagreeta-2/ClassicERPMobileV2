using System.Text.Json.Nodes;
using Mobile.Common;
using Oracle.ManagedDataAccess.Client;
using static Mobile.DataApi.Api;

namespace Mobile.DataApi;

// the unique index refused a row that could not be matched to a stored one
public class ImportEyeDuplicateException : Exception
{
    public int Row { get; }
    public ImportEyeDuplicateException(int row, Exception inner) : base("Row " + row + " already exists.", inner) { Row = row; }
}

// POST /mobile/v1/import-eye  - attendance / plucking rows into IMPORT_EYE. Ported from the old ImportEye.cs: same validation
// (ImportEyeParser), one transaction (any failure saves nothing), duplicates answered with the stored ID.
// Table, MaxRows, SkipDuplicates, ForceMcid, Sequence come from the 'import-eye' item (OPTIONS); LOCA/UNIT (MVC) from the control row.
public static class ImportEyeApi
{
    public static void Map(RouteGroupBuilder v1, Func<ControlRow, OracleConnection> open, ILogger log)
    {
        v1.MapMethods("/import-eye", new[] { "GET", "PUT", "PATCH", "DELETE" }, () => Fail(405, "Use POST /mobile/v1/import-eye to send attendance.")).ExcludeFromDescription();

        v1.MapPost("/import-eye", (HttpContext c, JsonObject body) => Guard(log, "import-eye", async () =>
        {
            var ctx = (Ctx)c.Items["ctx"]!; var ct = c.RequestAborted;
            var item = ctx.Item("import-eye");
            if (item == null) return Fail(503, "Attendance upload is not set up for this client.");
            var (err, by) = await AppUser(c, ctx, open, ct); if (err != null) return err;
            var maxRows = Math.Clamp(item.OptInt("MaxRows", 500), 1, 5000);
            var skipDup = item.OptBool("SkipDuplicates", true);
            // MCID: ForceMcid wins; otherwise the phone's machine code from M_MACHINE, sealed in the token at login (never the phone's own value)
            var mcid = item.Opt("ForceMcid", "") is { Length: > 0 } fm ? fm : ctx.Token?.MachineCode ?? "";
            // the agreed date rule: U_ENTDT - MaxDaysBack <= TRANSDATE <= U_ENTDT (default 5 days; MaxDaysBack=-1 switches it off)
            var maxBack = item.OptInt("MaxDaysBack", 5);
            var seq = item.Opt("Sequence", "");
            if (seq != "" && !Ident.IsValid(seq)) return Fail(500, "The request could not be completed.");

            var items = body["rows"] is JsonArray a ? a.ToList() : new List<JsonNode?> { body };
            if (items.Count == 0) return Fail(400, "No rows.");
            if (items.Count > maxRows) return Fail(400, $"Up to {maxRows} rows in one call.");
            var rows = new List<Dictionary<string, object?>>(); var errors = new List<object>();
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] is not JsonObject o) { errors.Add(new { row = i + 1, errors = new[] { "must be an object." } }); continue; }
                var errs = ImportEyeParser.Parse(o, out var values, mcid, requireEntryTime: ctx.IsPhoneLogin);
                if (errs.Count == 0) errs.AddRange(ImportEyeParser.DateRule(values, maxBack, DateTime.Now));
                if (errs.Count > 0) errors.Add(new { row = i + 1, errors = errs }); else rows.Add(values);
            }
            if (errors.Count > 0) return Results.Json(new { success = false, message = "Nothing was saved. Fix the rows listed.", errors }, statusCode: 400);

            var table = ctx.Table(item);
            using var con = open(ctx.Row); await con.OpenAsync(ct);
            if (ctx.Item("hazira-type") is { Op: OpType.Read } ht && rows.Any(r => r.ContainsKey("HAZIRA_CODE")))
            {
                // hazira_code must be one of this customer's Hazira Types (same rows the app downloads: LOCA / UNIT / DOC_YEAR in MVC)
                var q = MasterQuery.BuildSelect(ht, ctx.Row, ctx.Columns(ht));
                using var hc = con.CreateCommand(); hc.BindByName = true; hc.CommandText = q.Sql;
                foreach (var (k, v) in q.Binds) hc.Parameters.Add(k, OracleDbType.Varchar2).Value = v ?? DBNull.Value;
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var readable = true;
                try { using var rd = await hc.ExecuteReaderAsync(ct); while (await rd.ReadAsync(ct)) if (!rd.IsDBNull(0)) known.Add(rd.GetValue(0).ToString()!.Trim()); }
                catch (OracleException ex)   // e.g. the schema has no M_HAZIRATYPE: do not block attendance, accept the codes unchecked
                {
                    readable = false;
                    log.LogWarning("IMPORT_EYE: Hazira Type master not readable for control {Id} ({Error}); hazira_code not checked", ctx.Row.CtrlId, ex.Message.Split('\n')[0]);
                }
                var bad = readable ? ImportEyeParser.UnknownHaziraCodes(rows, known) : new();
                if (bad.Count > 0)
                    return Results.Json(new { success = false, message = "Nothing was saved. Fix the rows listed.", errors = bad.Select(b => new { row = b.Row, errors = new[] { b.Error } }) }, statusCode: 400);
            }
            // a phone for several estates: every row is saved under the LOCA of its division, not under the phone's
            var locas = new Dictionary<Dictionary<string, object?>, string>(ReferenceEqualityComparer.Instance);
            if (ctx.Item("division") is { Op: OpType.Read } dv && ctx.MultiEstate(dv))
            {
                var divisions = await ReadDivisions(con, ctx, dv, ct); var bad = new List<object>();
                for (var i = 0; i < rows.Count; i++)
                {
                    var (loca, why) = divisions.Find(rows[i].GetValueOrDefault("DIVISION") as string, rows[i].GetValueOrDefault("PTYPE") as string);
                    if (loca == null) bad.Add(new { row = i + 1, errors = new[] { why } }); else locas[rows[i]] = loca;
                }
                if (bad.Count > 0) return Results.Json(new { success = false, message = "Nothing was saved. Fix the rows listed.", errors = bad }, statusCode: 400);
            }
            using var tx = con.BeginTransaction();
            var ids = new List<long>(); var dups = new List<int>();
            try
            {
                foreach (var r in rows)
                {
                    if (skipDup && await FindSameKey(con, tx, ctx, item, table, r, ct) is { } old) { ids.Add(old); dups.Add(ids.Count); continue; }
                    // U_ENTDT = the phone's date-time at entry (u_entdt); older APKs that do not send it get the server time as before
                    var cols = new List<string> { "U_NAME", "O_USER", "T_ID" };
                    var vals = new List<string> { ":u_name", ":o_user", ":t_id" };
                    if (!r.ContainsKey("U_ENTDT")) { cols.Insert(1, "U_ENTDT"); vals.Insert(1, "SYSDATE"); }
                    if (seq != "") { cols.Insert(0, "ID"); vals.Insert(0, $"{MasterQuery.Schema(item, ctx.Row)}.{seq}.NEXTVAL"); }
                    using var cmd = con.CreateCommand(); cmd.Transaction = tx; cmd.BindByName = true;
                    cmd.Parameters.Add("u_name", OracleDbType.Varchar2).Value = by.Length > 10 ? by[..10] : by;
                    cmd.Parameters.Add("o_user", OracleDbType.Varchar2).Value = by;
                    cmd.Parameters.Add("t_id", OracleDbType.Varchar2).Value = "MOBILEAPI";
                    var n = 0;
                    foreach (var (col, v) in r)
                    {
                        cols.Add(col); vals.Add(":p" + n);
                        var p = v switch { DateTime => cmd.Parameters.Add("p" + n, OracleDbType.Date), decimal => cmd.Parameters.Add("p" + n, OracleDbType.Decimal), _ => cmd.Parameters.Add("p" + n, OracleDbType.Varchar2) };
                        p.Value = v; n++;
                    }
                    ctx.AddScopeColumns(cmd, item, cols, vals, locas.GetValueOrDefault(r));   // LOCA / UNIT from the control row, or the division's LOCA
                    ctx.AddStamps(cmd, item, cols, vals, by);     // PHONE_ID / APP_USER from the token (where IMPORT_EYE has them)
                    cmd.CommandText = $"INSERT INTO {table} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", vals)}) RETURNING ID INTO :rid";
                    var rid = cmd.Parameters.Add("rid", OracleDbType.Int64, System.Data.ParameterDirection.Output);
                    try { await cmd.ExecuteNonQueryAsync(ct); }
                    catch (OracleException ex) when (ex.Number == 1)   // unique index: the same row arrived twice at once; only this statement is undone
                    {
                        if (!skipDup || await FindSameKey(con, tx, ctx, item, table, r, ct) is not { } same) throw new ImportEyeDuplicateException(ids.Count + 1, ex);
                        ids.Add(same); dups.Add(ids.Count); continue;
                    }
                    ids.Add(Convert.ToInt64(rid.Value.ToString()));
                }
                tx.Commit();
            }
            catch (ImportEyeDuplicateException ex)
            {
                return Fail(409, $"Nothing was saved. Row {ex.Row} already exists (same estate, hazira_code, date, employee and app_record_id).");
            }
            var saved = ids.Count - dups.Count;
            log.LogInformation("IMPORT_EYE: {Count} row(s) from {By} for control {Id}, {Dup} already stored", ids.Count, by, ctx.Row.CtrlId, dups.Count);
            return Results.Json(new { success = true, count = ids.Count, saved, alreadyReceived = dups,
                message = dups.Count > 0 ? "Already received: row(s) " + string.Join(", ", dups) + " (not saved again)." : null, ids }, statusCode: saved > 0 ? 201 : 200);
        }));
    }

    static async Task<DivisionLocas> ReadDivisions(OracleConnection con, Ctx ctx, MasterItem division, CancellationToken ct)
    {
        using var c = con.CreateCommand(); c.BindByName = true;
        c.CommandText = $"SELECT CODE, PTYPE, LOCA FROM {ctx.Table(division)} WHERE 1 = 1{ctx.ScopeSql(division)}";
        ctx.BindScope(c, division);
        var list = new List<(string?, string?, string?)>();
        using var rd = await c.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct)) list.Add((rd.IsDBNull(0) ? null : rd.GetString(0), rd.IsDBNull(1) ? null : rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2)));
        return new DivisionLocas(list);
    }

    // ID of the stored row with the same estate + hazira_code + date + worker + app_record_id (empty = empty), or null
    static async Task<long?> FindSameKey(OracleConnection con, OracleTransaction tx, Ctx ctx, MasterItem item, string table, Dictionary<string, object?> r, CancellationToken ct)
    {
        using var c = con.CreateCommand(); c.Transaction = tx; c.BindByName = true;
        var conds = new List<string>();
        foreach (var col in new[] { "TEAESTATE", "HAZIRA_CODE", "TRANSDATE", "ECODE", "APP_RECORD_ID" })
        {
            r.TryGetValue(col, out var v); var name = col.ToLowerInvariant();
            if (col == "TRANSDATE") { conds.Add($"TRUNC({col}) = :{name}"); c.Parameters.Add(name, OracleDbType.Date).Value = v; }
            else { conds.Add($"NVL({col}, CHR(1)) = :{name}"); c.Parameters.Add(name, OracleDbType.Varchar2).Value = v ?? "\u0001"; }
        }
        c.CommandText = $"SELECT MIN(ID) FROM {table} WHERE {string.Join(" AND ", conds)}{ctx.ScopeSql(item)}";
        ctx.BindScope(c, item);
        var id = await c.ExecuteScalarAsync(ct);
        return id is null or DBNull ? null : Convert.ToInt64(id.ToString());
    }
}
