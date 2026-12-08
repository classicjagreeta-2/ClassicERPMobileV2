using Mobile.Common;
using Oracle.ManagedDataAccess.Client;

namespace Mobile.DataApi;

// What one request knows: the control row behind the token, and its merged MOBILE_MASTER_CONFIG items.
public class Ctx
{
    public ControlRow Row { get; }
    public List<MasterItem> Items { get; }
    readonly Func<MasterItem, ISet<string>?> _columns;
    // columns: the LOCA / UNIT / DOC_YEAR columns a table really has (looked up once and cached by the caller); null = not checked
    public Ctx(ControlRow row, List<MasterItem> items, Func<MasterItem, ISet<string>?>? columns = null) { Row = row; Items = items; _columns = columns ?? (_ => null); }

    public MasterItem? Item(string key) => Items.FirstOrDefault(i => i.ItemKey.Equals(key, StringComparison.OrdinalIgnoreCase));
    public string Table(MasterItem m) => MasterQuery.Schema(m, Row) + "." + m.Table;
    // VB skips a missing column; MVC skips only a missing DOC_YEAR and names a missing LOCA / UNIT in its error (MasterQuery.Scope)
    public ISet<string>? Columns(MasterItem m) => m.UnitFilter ? _columns(m) : null;

    // MVC: LOCA + UNIT (+ DOC_YEAR); VB: LOCA (+ DOC_YEAR), only the columns the table has. Values come from the control row, never from the phone.
    public List<(string Column, string Bind, string Value)> Scope(MasterItem m) => MasterQuery.Scope(m, Row, Columns(m));

    public string ScopeSql(MasterItem m) => string.Concat(Scope(m).Select(s => $" AND {s.Column} = :{s.Bind}"));

    public void BindScope(OracleCommand c, MasterItem m)
    {
        foreach (var s in Scope(m)) c.Parameters.Add(s.Bind, OracleDbType.Varchar2).Value = s.Value;
    }

    // extra columns for an INSERT into a scoped table (the row gets the company's LOCA / UNIT / DOC_YEAR)
    public void AddScopeColumns(OracleCommand c, MasterItem m, List<string> cols, List<string> vals)
    {
        foreach (var s in Scope(m)) { cols.Add(s.Column); vals.Add(":" + s.Bind); c.Parameters.Add(s.Bind, OracleDbType.Varchar2).Value = s.Value; }
    }
}

public static class Api
{
    public static IResult Fail(int status, string message) => Results.Json(new { success = false, message }, statusCode: status);

    public static OracleCommand Cmd(OracleConnection con, OracleTransaction? tx, string sql, params (string Name, string? Value)[] ps)
    {
        var c = con.CreateCommand();
        c.Transaction = tx;
        c.BindByName = true;
        c.CommandText = sql;
        foreach (var (n, v) in ps) c.Parameters.Add(n, OracleDbType.Varchar2).Value = (object?)v ?? DBNull.Value;
        return c;
    }

    public static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static async Task<IResult> Guard(ILogger log, string what, Func<Task<IResult>> f)
    {
        try { return await f(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "{What} failed", what); return Fail(500, "The request could not be completed."); }
    }

    // The signed-in user that face / consent / attendance calls write into their audit columns.
    // - Company WITH an active 'user-login' item: the phone signs an ERP user in itself and names it in header x-app-user; the user must
    //   exist in that table (and pass its role filter) - checked here so the audit columns cannot be made up.
    // - Company WITHOUT one (item missing or ACTIVE = 'N'): the MOBILE_CONTROL login from the token (MOBILE_CONTROL + M_MACHINE only,
    //   no ERP user table). x-app-user may be left out; if sent it must be that login.
    public static async Task<(IResult? Error, string By)> AppUser(HttpContext http, Ctx ctx, Func<ControlRow, OracleConnection> open, CancellationToken ct)
    {
        var user = http.Request.Headers["x-app-user"].ToString().Trim();
        // the user API 2 already checked (user-login + user-schema-link) when it issued this token: no second lookup, and the header cannot name someone else
        if (http.Items["tokenUser"] is string tu && tu.Length > 0)
            return user.Length > 0 && !user.Equals(tu, StringComparison.OrdinalIgnoreCase)
                ? (Fail(403, "This token belongs to another user. Sign in again."), "")
                : (null, tu);
        var login = ctx.Item("user-login");
        if (login == null || login.Columns.Count == 0)
        {
            var (err, by) = ControlLoginUser.Resolve(user, ctx.Row.UserId);
            return err is { } e ? (Fail(e.Status, e.Message), "") : (null, by);
        }
        if (user.Length is 0 or > 30) return (Fail(400, "Send the signed-in user in header x-app-user."), "");
        using var con = open(ctx.Row);
        await con.OpenAsync(ct);
        var sql = $"SELECT COUNT(*) FROM {ctx.Table(login)} WHERE UPPER(TRIM({login.Columns[0]})) = UPPER(:u)";
        using var c = con.CreateCommand();
        c.BindByName = true;
        c.Parameters.Add("u", OracleDbType.Varchar2).Value = user;
        if (login.FilterColumn != null && login.FilterValues.Count > 0)
        {
            var names = new List<string>();
            for (var i = 0; i < login.FilterValues.Count; i++) { names.Add("UPPER(:f" + i + ")"); c.Parameters.Add("f" + i, OracleDbType.Varchar2).Value = login.FilterValues[i]; }
            sql += $" AND UPPER(TRIM({login.FilterColumn})) IN ({string.Join(", ", names)})";
        }
        c.CommandText = sql;
        if (Convert.ToInt32(await c.ExecuteScalarAsync(ct)) == 0) return (Fail(403, "This user is not allowed to use the mobile app."), "");
        return (null, user);
    }
}
