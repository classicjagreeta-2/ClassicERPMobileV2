using Mobile.Common;
using Oracle.ManagedDataAccess.Client;

namespace Mobile.DataApi;

// Refused = the reply to send (null = fine); User = the checked ERP user (null when the company has no ERP user check); Units = the units the
// user may use (["ALL"] = every unit of the LOCA; null when not checked).
public record GateResult(IResult? Refused, string? User, List<string>? Units);

// The customer-end checks made when API 2 issues or refreshes its token (see Mobile.Common.UserGate):
//   user-login       - the ERP user is in the customer's user table (USER_JAG); for the phone login also the password and the phone
//   user-schema-link - the units the user may use (agreed 08-Dec-2026: no rows = all units; rows = those units; MVC: the phone's unit must be one)
public static class UserGateApi
{
    static IResult Refuse(int status, string reason, string message) => Results.Json(new { success = false, reason, message }, statusCode: status);
    static GateResult No(int status, string reason, string message) => new(Refuse(status, reason, message), null, null);

    // Phone login (POST /auth/login, password given) and its refresh (password null), in the agreed order:
    //   phone registered in USER_JAG -> user (+ password) right -> phone registered for THIS user -> units (USER_SCHEMA_LINK).
    //   With PhoneCheck=Machine the two USER_JAG phone checks are left out: M_MACHINE alone decides about the phone.
    // The phone itself (token = this phone, M_MACHINE) is checked by the caller before.
    public static async Task<GateResult> PhoneUser(string user, string? password, string phoneKey, string phoneIdKey, Ctx ctx,
        Func<ControlRow, OracleConnection> open, ILogger log, CancellationToken ct)
    {
        var login = ctx.Item(UserGate.UserLogin);
        if (login == null || login.Columns.Count == 0)
            return No(503, "login-not-set-up", "User login is not set up for this company (the 'user-login' item is missing or off).");
        try
        {
            var byMachine = UserGate.PhoneByMachine(login);
            if (byMachine && MachineItem(ctx) == null) return new(MachineCheckOff(ctx, log), null, null);
            // PhoneCheck=None: no phone check at the client; handled like byMachine here (the USER_JAG phone checks are left out)
            byMachine |= UserGate.PhoneNotChecked(login);
            var storedPhone = byMachine ? "" : PhoneIds.Stored(phoneKey, UserGate.PhoneFormat(login), phoneIdKey);
            using var con = open(ctx.Row);
            await con.OpenAsync(ct);

            var phoneUsers = byMachine ? new List<string>() : await Strings(con, UserGate.BuildPhoneUsers(login, ctx.Row, storedPhone), ct);
            if (!byMachine && phoneUsers.Count == 0)
            {
                log.LogWarning("Login refused for control {Id}: phone {Phone} is not registered in {Table}", ctx.Row.CtrlId, phoneKey, login.Table);
                return No(403, "phone-not-registered", "This phone is not registered for any user. Send the Phone ID to the Classic Leaf2Cup Team.");
            }

            if (password != null)
            {
                var stored = await Pairs(con, UserGate.BuildPassword(login, ctx.Row, user), ct);
                var format = UserGate.PasswordFormat(login);
                // the same reply for an unknown user and a wrong password
                if (!stored.Any(s => PasswordCheck.Verify(format, password, s.Value, s.User)))
                {
                    log.LogWarning("Login refused for control {Id}: wrong user or password for {User} on phone {Phone}", ctx.Row.CtrlId, user, phoneKey);
                    return No(401, "login-failed", "User ID or password is wrong.");
                }
            }
            else if (await Count(con, UserGate.BuildUserExists(login, ctx.Row, user), ct) == 0)
            {
                log.LogWarning("Refresh refused for control {Id}: user {User} is no longer in {Table}", ctx.Row.CtrlId, user, login.Table);
                return No(403, "user-not-allowed", "This user is not allowed to use the mobile app.");
            }

            if (!byMachine && !phoneUsers.Contains(user, StringComparer.OrdinalIgnoreCase))
            {
                log.LogWarning("Login refused for control {Id}: phone {Phone} is registered for another user than {User}", ctx.Row.CtrlId, phoneKey, user);
                return No(403, "phone-not-linked", "This phone is registered for another user.");
            }

            var (ok, units) = await Units(con, ctx, user, ct);
            if (!ok) return NoUnit(ctx, user, log);
            return new(null, user, units);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Phone login check failed for control {Id}", ctx.Row.CtrlId);
            return No(503, "user-check-failed", "The user could not be checked at the customer's database.");
        }
    }

    // Every data call of a phone that logged in with /auth/login: user still in USER_JAG and this phone still registered for the user.
    // With PhoneCheck=Machine: user still in USER_JAG and this phone still on a machine of the company (M_MACHINE).
    // null = fine; otherwise the reply (403 access-removed: the app deletes its API 2 token and shows the login screen).
    public static async Task<IResult?> StillRegistered(string user, string phoneKey, string phoneIdKey, Ctx ctx,
        Func<ControlRow, OracleConnection> open, ILogger log, CancellationToken ct)
    {
        var login = ctx.Item(UserGate.UserLogin);
        if (login == null || login.Columns.Count == 0)
            return Refuse(503, "login-not-set-up", "User login is not set up for this company (the 'user-login' item is missing or off).");
        try
        {
            if (UserGate.PhoneNotChecked(login))
            {
                using var ncon = open(ctx.Row);
                await ncon.OpenAsync(ct);
                if (await Count(ncon, UserGate.BuildUserExists(login, ctx.Row, user), ct) > 0) return null;
                log.LogWarning("API 2 call refused for control {Id}: user {User} no longer in {Table}", ctx.Row.CtrlId, user, login.Table);
                return Refuse(403, "access-removed", "This user is no longer registered at the client. Log in again or contact the Classic Leaf2Cup Team.");
            }
            if (UserGate.PhoneByMachine(login))
            {
                if (MachineItem(ctx) is not { } mi) return MachineCheckOff(ctx, log);
                using var mcon = open(ctx.Row);
                await mcon.OpenAsync(ct);
                if (await Count(mcon, UserGate.BuildUserExists(login, ctx.Row, user), ct) > 0 && await OnMachine(mcon, mi, phoneKey, phoneIdKey, ctx, ct)) return null;
                log.LogWarning("API 2 call refused for control {Id}: user {User} no longer in {Table}, or phone {Phone} on no machine", ctx.Row.CtrlId, user, login.Table, phoneKey);
                return Refuse(403, "access-removed", "This user or phone is no longer registered at the client. Log in again or contact the Classic Leaf2Cup Team.");
            }
            var q = UserGate.BuildStillRegistered(login, ctx.Row, user, PhoneIds.Stored(phoneKey, UserGate.PhoneFormat(login), phoneIdKey));
            using var con = open(ctx.Row);
            await con.OpenAsync(ct);
            if (await Count(con, q, ct) > 0) return null;
            log.LogWarning("API 2 call refused for control {Id}: user {User} / phone {Phone} no longer registered in {Table}", ctx.Row.CtrlId, user, phoneKey, login.Table);
            return Refuse(403, "access-removed", "This user or phone is no longer registered at the client. Log in again or contact the Classic Leaf2Cup Team.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "USER_JAG check failed for control {Id}", ctx.Row.CtrlId);
            return Refuse(503, "user-check-failed", "The user could not be checked at the customer's database.");
        }
    }

    static MasterItem? MachineItem(Ctx ctx) => ctx.Item("machine") is { Op: OpType.Control } mi ? mi : null;

    // PhoneCheck=Machine without an active machine check: nothing would check the phone, so nobody gets in
    static IResult MachineCheckOff(Ctx ctx, ILogger log)
    {
        log.LogError("Control {Id}: user-login has PhoneCheck=Machine but the 'machine' item is missing or off", ctx.Row.CtrlId);
        return Refuse(503, "login-not-set-up", "The phone check is not set up for this company (the 'machine' item is missing or off).");
    }

    // the phone is on a machine of the company's LOCA (+ UNIT): the same condition as the machine check at login (Program.cs, MachineCheck)
    static async Task<bool> OnMachine(OracleConnection con, MasterItem mi, string phoneKey, string phoneIdKey, Ctx ctx, CancellationToken ct)
    {
        MasterQuery.Validate(mi, ctx.Row);
        using var cmd = con.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = $"SELECT COUNT(*) FROM {ctx.Table(mi)} WHERE UPPER(REPLACE(REPLACE(REPLACE(TRIM({mi.Columns.ElementAtOrDefault(0) ?? "PHONE_ID"}), ' ', ''), '-', ''), ':', '')) = :dev{ctx.ScopeSql(mi)}";
        cmd.Parameters.Add("dev", OracleDbType.Varchar2).Value = PhoneIds.Stored(phoneKey, mi.Opt("PhoneFormat", "Hmac"), phoneIdKey);
        ctx.BindScope(cmd, mi);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) > 0;
    }

    static GateResult NoUnit(Ctx ctx, string user, ILogger log)
    {
        log.LogWarning("API 2 sign-in refused for control {Id}: user {User} has no access to unit {Unit}", ctx.Row.CtrlId, user, ctx.Row.Unit);
        var where = ctx.Row.Mode == AppMode.MVC ? $"{ctx.Row.Loca} / {ctx.Row.Unit}" : ctx.Row.Loca;
        return No(403, "no-unit-access", $"This user has no access to this unit ({where}).");
    }

    // the user's units from USER_SCHEMA_LINK; no active link item = all units
    static async Task<(bool Ok, List<string> Units)> Units(OracleConnection con, Ctx ctx, string user, CancellationToken ct)
    {
        var link = ctx.Item(UserGate.SchemaLink);
        if (link == null) return (true, new List<string> { UnitAccess.All });
        return UnitAccess.Decide(await Strings(con, UserGate.BuildUnits(link, ctx.Row, user), ct), ctx.Row);
    }

    static OracleCommand Command(OracleConnection con, BuiltQuery q)
    {
        var cmd = con.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = q.Sql;
        foreach (var (k, v) in q.Binds) cmd.Parameters.Add(k, OracleDbType.Varchar2).Value = v ?? DBNull.Value;
        return cmd;
    }

    static async Task<int> Count(OracleConnection con, BuiltQuery q, CancellationToken ct)
    {
        using var cmd = Command(con, q);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    // password value + user column, both exactly as stored (not trimmed)
    static async Task<List<(string? Value, string? User)>> Pairs(OracleConnection con, BuiltQuery q, CancellationToken ct)
    {
        using var cmd = Command(con, q);
        using var rd = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(string?, string?)>();
        while (await rd.ReadAsync(ct) && list.Count < 1000)
            list.Add((rd.IsDBNull(0) ? null : rd.GetValue(0).ToString(), rd.IsDBNull(1) ? null : rd.GetValue(1).ToString()));
        return list;
    }

    static async Task<List<string>> Strings(OracleConnection con, BuiltQuery q, CancellationToken ct, bool keepCase = false)
    {
        using var cmd = Command(con, q);
        using var rd = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await rd.ReadAsync(ct) && list.Count < 1000)
            if (!rd.IsDBNull(0)) { var s = rd.GetValue(0).ToString()!; list.Add(keepCase ? s : s.Trim()); }
        return list;
    }
}
