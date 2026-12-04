using Mobile.Common;
using Oracle.ManagedDataAccess.Client;

namespace Mobile.DataApi;

// The customer-end checks made when API 2 issues or refreshes its token (see Mobile.Common.UserGate):
//   1. user-login       - the ERP user (header x-app-user) is in the customer's user table (USER_JAG)
//   2. user-schema-link - the user has a link row for this company (USER_SCHEMA_LINK)
// A company without an active 'user-login' item has no ERP user check: (null, null) = go ahead, as before.
public static class UserGateApi
{
    static IResult Refuse(int status, string reason, string message) => Results.Json(new { success = false, reason, message }, statusCode: status);

    // the user to check: the one sealed into the token (refresh), otherwise the header. A header that names someone else than the token is refused.
    public static (IResult? Refused, string? User) Pick(HttpContext http, string? tokenUser)
    {
        var header = http.Request.Headers["x-app-user"].ToString().Trim();
        if (!string.IsNullOrEmpty(tokenUser))
            return header.Length > 0 && !header.Equals(tokenUser, StringComparison.OrdinalIgnoreCase)
                ? (Refuse(403, "user-mismatch", "This token belongs to another user. Sign in again."), null)
                : (null, tokenUser);
        return (null, header.Length == 0 ? null : header);
    }

    // (null, user) = fine (user is null when the company has no ERP user check); (reply, null) = refused
    public static async Task<(IResult? Refused, string? User)> Check(string? user, Ctx ctx, Func<ControlRow, OracleConnection> open, ILogger log, CancellationToken ct)
    {
        var login = ctx.Item(UserGate.UserLogin);
        if (login == null || login.Columns.Count == 0) return (null, null);
        if (string.IsNullOrEmpty(user) || user.Length > 30)
            return (Refuse(400, "user-required", "Send the signed-in ERP user in header x-app-user."), null);
        try
        {
            using var con = open(ctx.Row);
            await con.OpenAsync(ct);

            if (await Count(con, UserGate.BuildUserExists(login, ctx.Row, user), ct) == 0)
            {
                log.LogWarning("API 2 sign-in refused for control {Id}: user {User} is not in {Table}", ctx.Row.CtrlId, user, login.Table);
                return (Refuse(403, "user-not-allowed", "This user is not allowed to use the mobile app."), null);
            }

            var link = ctx.Item(UserGate.SchemaLink);
            if (link != null && link.Columns.Count > 0 &&
                await Count(con, UserGate.BuildAccess(link, ctx.Row, user, ctx.Columns(link)), ct) == 0)
            {
                log.LogWarning("API 2 sign-in refused for control {Id}: user {User} has no access in {Table}", ctx.Row.CtrlId, user, link.Table);
                var where = ctx.Row.Mode == AppMode.MVC ? $"{ctx.Row.Loca} / {ctx.Row.Unit}" : ctx.Row.Loca;
                return (Refuse(403, "no-schema-access", $"This user has no access to {where} for the mobile app."), null);
            }
            return (null, user);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "User check failed for control {Id}", ctx.Row.CtrlId);
            return (Refuse(503, "user-check-failed", "The user could not be checked at the customer's database."), null);
        }
    }

    static async Task<int> Count(OracleConnection con, BuiltQuery q, CancellationToken ct)
    {
        using var cmd = con.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = q.Sql;
        foreach (var (k, v) in q.Binds) cmd.Parameters.Add(k, OracleDbType.Varchar2).Value = v ?? DBNull.Value;
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }
}
