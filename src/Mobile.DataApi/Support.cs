using Mobile.Common;
using Oracle.ManagedDataAccess.Client;

namespace Mobile.DataApi;

// What one request knows: the control row behind the token, and its merged MOBILE_MASTER_CONFIG items.
public class Ctx
{
    public ControlRow Row { get; }
    public List<MasterItem> Items { get; }
    readonly Func<MasterItem, ISet<string>?> _columns;
    readonly Func<MasterItem, ISet<string>> _stampColumns;
    // the API 2 token of this call (null outside the v1 group)
    public ClientConfig? Token { get; }
    // columns: the LOCA / UNIT / DOC_YEAR columns a table really has (looked up once and cached by the caller); null = not checked
    // stampColumns: which of PHONE_ID / APP_USER a table has (only those are stamped)
    public Ctx(ControlRow row, List<MasterItem> items, Func<MasterItem, ISet<string>?>? columns = null, ClientConfig? token = null,
        Func<MasterItem, ISet<string>>? stampColumns = null)
    {
        Row = row; Items = items; _columns = columns ?? (_ => null); Token = token;
        _stampColumns = stampColumns ?? (_ => new HashSet<string>());
    }

    // a phone that logged in with POST /auth/login (per-phone activation): its rows must carry u_entdt and are stamped with its Phone ID
    public bool IsPhoneLogin => !string.IsNullOrEmpty(Token?.PhoneId);

    // Every transaction carries the Phone ID and the logged-in user, both from the signed token (never from the phone's data), in the
    // columns PHONE_ID / APP_USER where the table has them. by = the user the call already resolved (used for older tokens without AppUser).
    public void AddStamps(OracleCommand c, MasterItem m, List<string> cols, List<string> vals, string? by)
    {
        var have = _stampColumns(m);
        void Add(string col, string? value)
        {
            if (string.IsNullOrEmpty(value) || !have.Contains(col) || cols.Contains(col, StringComparer.OrdinalIgnoreCase)) return;
            var bind = "st_" + col.ToLowerInvariant();
            cols.Add(col); vals.Add(":" + bind);
            c.Parameters.Add(bind, OracleDbType.Varchar2).Value = value.Length > 60 ? value[..60] : value;
        }
        Add("PHONE_ID", Token?.PhoneId);
        var user = string.IsNullOrEmpty(Token?.AppUser) ? by : Token!.AppUser;
        Add("APP_USER", user is { Length: > 30 } ? user[..30] : user);
    }

    // LOCA / UNIT columns the table really has (looked up whatever UNIT_FILTER says).
    //   forWrite = false (master reads): every one the table has, so each row shows its LOCA / UNIT.
    //   forWrite = true  (transactions): only those the company has a value for (a VB company has no UNIT); the value is the company's.
    public List<string> LocaUnitColumns(MasterItem m, bool forWrite)
    {
        var have = _columns(m); var list = new List<string>();
        if (have == null || have.Count == 0) return list;
        if (have.Contains("LOCA") && (!forWrite || !string.IsNullOrWhiteSpace(Row.Loca))) list.Add("LOCA");
        if (have.Contains("UNIT") && (!forWrite || !string.IsNullOrWhiteSpace(Row.Unit))) list.Add("UNIT");
        return list;
    }

    // the columns the server itself fills on a transaction (LOCA / UNIT / DOC_YEAR): a value the phone sends for one of them is ignored
    public ISet<string> ServerFilledColumns(MasterItem m) =>
        new HashSet<string>(Scope(m).Select(s => s.Column).Concat(LocaUnitColumns(m, true)), StringComparer.OrdinalIgnoreCase);

    public MasterItem? Item(string key) => Items.FirstOrDefault(i => i.ItemKey.Equals(key, StringComparison.OrdinalIgnoreCase));
    public string Table(MasterItem m) => MasterQuery.Schema(m, Row) + "." + m.Table;
    // VB skips a missing column; MVC skips only a missing DOC_YEAR and names a missing LOCA / UNIT in its error (MasterQuery.Scope)
    public ISet<string>? Columns(MasterItem m) => m.UnitFilter ? _columns(m) : null;

    // MVC: LOCA + UNIT (+ DOC_YEAR); VB: LOCA (+ DOC_YEAR), only the columns the table has. Values come from the control row, never from the phone.
    public List<(string Column, string Bind, string Value)> Scope(MasterItem m) => MasterQuery.Scope(m, Row, Columns(m));

    // conditions for reading / finding rows: several LOCAs when the item covers several estates (OPTIONS Locas)
    public string ScopeSql(MasterItem m) => string.Concat(MasterQuery.Where(m, Row, Columns(m)).Select(w => " AND " + w.Condition));

    // true = this item is really read for more than one estate (the option is on and the table has LOCA)
    public bool MultiEstate(MasterItem m) => Estates.Of(m, Row).Count > 1 && Scope(m).Any(s => s.Column == "LOCA");

    public void BindScope(OracleCommand c, MasterItem m)
    {
        foreach (var w in MasterQuery.Where(m, Row, Columns(m)))
            foreach (var (bind, value) in w.Values) c.Parameters.Add(bind, OracleDbType.Varchar2).Value = value;
    }

    // extra columns for an INSERT into a scoped table (the row gets the company's LOCA / UNIT / DOC_YEAR)
    // every transaction gets the company's LOCA / UNIT where the table has those columns (whatever UNIT_FILTER says), plus DOC_YEAR when filtered
    // loca: the estate this row belongs to, when the phone covers several (read from the division / employee master, never from the phone)
    public void AddScopeColumns(OracleCommand c, MasterItem m, List<string> cols, List<string> vals, string? loca = null)
    {
        foreach (var s in Scope(m)) { cols.Add(s.Column); vals.Add(":" + s.Bind); c.Parameters.Add(s.Bind, OracleDbType.Varchar2).Value = s.Column == "LOCA" ? loca ?? s.Value : s.Value; }
        foreach (var col in LocaUnitColumns(m, true))
        {
            if (cols.Contains(col, StringComparer.OrdinalIgnoreCase)) continue;
            var bind = "lu_" + col.ToLowerInvariant();
            cols.Add(col); vals.Add(":" + bind);
            c.Parameters.Add(bind, OracleDbType.Varchar2).Value = (col == "LOCA" ? loca ?? Row.Loca : Row.Unit)!.Trim();
        }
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

    // The signed-in user that face / consent / attendance / upload calls write into their audit columns: the user that logged in on this
    // phone (POST /auth/login), sealed in the token and re-checked in USER_JAG on every call. (The older app's header x-app-user was removed.)
    public static Task<(IResult? Error, string By)> AppUser(HttpContext http, Ctx ctx, Func<ControlRow, OracleConnection> open, CancellationToken ct) =>
        Task.FromResult(string.IsNullOrEmpty(ctx.Token?.AppUser)
            ? ((IResult?)Fail(401, "Log in again (POST /mobile/v1/auth/login)."), "")
            : ((IResult?)null, ctx.Token!.AppUser!));
}
