using System.Security.Cryptography;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace Mobile.Common;

public class DeviceRow
{
    public string DeviceKey { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public long CtrlId { get; set; }
    public string? UserId { get; set; }
    public string? SecretHash { get; set; }
    public bool Active { get; set; }
    public int Epoch { get; set; }
    public DateTime? ActivatedOn { get; set; }
    public DateTime? LastRenewed { get; set; }
}

public enum ActivateStatus { Ok, BadCode, DeviceLimit }
public record ActivateResult(ActivateStatus Status, long CtrlId = 0, string? UserId = null, string? Secret = null);

// CLASSICNEW.MOBILE_ACTIVATION / MOBILE_DEVICE / MOBILE_AUDIT (sql\11_device_activation.sql).
// Every APK carries the same app login, so the customer is found from the one-time activation code, and afterwards from the phone's own secret.
public class DeviceRepository
{
    readonly string _cs;
    public DeviceRepository(string connectionString) => _cs = connectionString;

    const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // no 0 O 1 I

    // "E10F 575B-..." and "e10f575b..." are the same phone
    public static string DeviceKey(string id) => new string(id.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    // 10 random characters of a 32 character alphabet (50 bits), shown as XXXXX-XXXXX
    public static string NewCode()
    {
        var chars = new char[10];
        for (int i = 0; i < chars.Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(chars, 0, 5) + "-" + new string(chars, 5, 5);
    }

    public static string NormCode(string code) => new string(code.ToUpperInvariant().Where(ch => Alphabet.Contains(ch)).ToArray());
    static string CodeHash(string code) => Hashing.HashApiKey(NormCode(code));

    public static string NewSecret() => Hashing.NewApiKey();
    public static string SecretHash(string secret) => Hashing.HashApiKey(secret);

    // the office issues a one-time code for a customer; returns the code (shown once, only its hash is stored) and when it expires
    public async Task<(string Code, DateTime Expires)> CreateActivation(long ctrlId, string? userId, int hours, string createdBy, CancellationToken ct = default)
    {
        var code = NewCode();
        using var con = new OracleConnection(_cs);
        await con.OpenAsync(ct);
        using var cmd = con.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = "INSERT INTO CLASSICNEW.MOBILE_ACTIVATION (ACT_ID, CODE_HASH, CTRL_ID, USER_ID, EXPIRES, CREATED_BY, CREATED_ON) " +
            "VALUES (SEQ_MOBILE_ACTIVATION.NEXTVAL, :h, :c, :u, SYSDATE + :hrs / 24, :creator, SYSDATE) RETURNING EXPIRES INTO :ex";
        cmd.Parameters.Add("h", OracleDbType.Varchar2).Value = CodeHash(code);
        cmd.Parameters.Add("c", OracleDbType.Int64).Value = ctrlId;
        cmd.Parameters.Add("u", OracleDbType.Varchar2).Value = (object?)userId ?? DBNull.Value;
        cmd.Parameters.Add("hrs", OracleDbType.Int32).Value = hours;
        cmd.Parameters.Add("creator", OracleDbType.Varchar2).Value = createdBy;
        var ex = cmd.Parameters.Add("ex", OracleDbType.Date, System.Data.ParameterDirection.Output);
        await cmd.ExecuteNonQueryAsync(ct);
        return (code, ((OracleDate)ex.Value).Value);
    }

    // Uses the code (once) and registers the phone for the code's customer, in one transaction: a refused phone (limit reached) does not burn the code.
    // A phone that is already known (re-install, new code) gets a new secret and its reset epoch is raised.
    public async Task<ActivateResult> Activate(string code, string deviceId, string ip, CancellationToken ct = default)
    {
        var hash = CodeHash(code);
        var key = DeviceKey(deviceId);
        using var con = new OracleConnection(_cs);
        await con.OpenAsync(ct);
        using var tx = con.BeginTransaction();
        OracleCommand Cmd(string sql)
        {
            var c = con.CreateCommand();
            c.Transaction = tx; c.BindByName = true; c.CommandText = sql;
            return c;
        }

        using (var claim = Cmd("UPDATE CLASSICNEW.MOBILE_ACTIVATION SET USED_ON = SYSDATE, USED_DEVICE = :d WHERE CODE_HASH = :h AND USED_ON IS NULL AND EXPIRES > SYSDATE"))
        {
            claim.Parameters.Add("d", OracleDbType.Varchar2).Value = key;
            claim.Parameters.Add("h", OracleDbType.Varchar2).Value = hash;
            if (await claim.ExecuteNonQueryAsync(ct) != 1) { tx.Rollback(); return new ActivateResult(ActivateStatus.BadCode); }
        }

        long ctrl; string? user;
        using (var rd = Cmd("SELECT CTRL_ID, USER_ID FROM CLASSICNEW.MOBILE_ACTIVATION WHERE CODE_HASH = :h"))
        {
            rd.Parameters.Add("h", OracleDbType.Varchar2).Value = hash;
            using var r = await rd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            ctrl = Convert.ToInt64(r.GetValue(0));
            user = r.IsDBNull(1) ? null : r.GetString(1).Trim();
        }

        using (var lim = Cmd("SELECT (SELECT MAX_DEVICES FROM CLASSICNEW.MOBILE_CONTROL WHERE CTRL_ID = :c), " +
                             "(SELECT COUNT(*) FROM CLASSICNEW.MOBILE_DEVICE WHERE CTRL_ID = :c AND STATUS = 'A' AND DEVICE_KEY <> :k) FROM DUAL"))
        {
            lim.Parameters.Add("c", OracleDbType.Int64).Value = ctrl;
            lim.Parameters.Add("k", OracleDbType.Varchar2).Value = key;
            using var r = await lim.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            if (!r.IsDBNull(0) && Convert.ToInt32(r.GetValue(1)) >= Convert.ToInt32(r.GetValue(0)))
            { tx.Rollback(); return new ActivateResult(ActivateStatus.DeviceLimit, ctrl); }
        }

        var secret = NewSecret();
        using (var mg = Cmd("MERGE INTO CLASSICNEW.MOBILE_DEVICE d USING (SELECT :k AS DEVICE_KEY FROM DUAL) s ON (d.DEVICE_KEY = s.DEVICE_KEY) " +
            "WHEN MATCHED THEN UPDATE SET DEVICE_ID = :id, CTRL_ID = :c, USER_ID = :u, SECRET_HASH = :s, STATUS = 'A', RESET_EPOCH = NVL(d.RESET_EPOCH, 0) + 1, " +
            "ACTIVATED_ON = SYSDATE, LAST_RENEWED = SYSDATE, FIRST_IP = :ip " +
            "WHEN NOT MATCHED THEN INSERT (DEVICE_KEY, DEVICE_ID, CTRL_ID, USER_ID, SECRET_HASH, STATUS, RESET_EPOCH, ACTIVATED_ON, LAST_RENEWED, FIRST_IP) " +
            "VALUES (:k, :id, :c, :u, :s, 'A', 0, SYSDATE, SYSDATE, :ip)"))
        {
            mg.Parameters.Add("k", OracleDbType.Varchar2).Value = key;
            mg.Parameters.Add("id", OracleDbType.Varchar2).Value = deviceId;
            mg.Parameters.Add("c", OracleDbType.Int64).Value = ctrl;
            mg.Parameters.Add("u", OracleDbType.Varchar2).Value = (object?)user ?? DBNull.Value;
            mg.Parameters.Add("s", OracleDbType.Varchar2).Value = SecretHash(secret);
            mg.Parameters.Add("ip", OracleDbType.Varchar2).Value = ip;
            await mg.ExecuteNonQueryAsync(ct);
        }
        tx.Commit();
        return new ActivateResult(ActivateStatus.Ok, ctrl, user, secret);
    }

    const string DeviceCols = "DEVICE_KEY, DEVICE_ID, CTRL_ID, USER_ID, SECRET_HASH, STATUS, RESET_EPOCH, ACTIVATED_ON, LAST_RENEWED";

    static DeviceRow MapDevice(System.Data.Common.DbDataReader r) => new()
    {
        DeviceKey = r.GetString(0), DeviceId = r.IsDBNull(1) ? "" : r.GetString(1), CtrlId = Convert.ToInt64(r.GetValue(2)),
        UserId = r.IsDBNull(3) ? null : r.GetString(3).Trim(), SecretHash = r.IsDBNull(4) ? null : r.GetString(4),
        Active = !r.IsDBNull(5) && r.GetString(5).Trim() == "A", Epoch = r.IsDBNull(6) ? 0 : Convert.ToInt32(r.GetValue(6)),
        ActivatedOn = r.IsDBNull(7) ? null : r.GetDateTime(7), LastRenewed = r.IsDBNull(8) ? null : r.GetDateTime(8)
    };

    public async Task<DeviceRow?> Find(string deviceId, CancellationToken ct = default)
    {
        using var con = new OracleConnection(_cs);
        await con.OpenAsync(ct);
        using var cmd = con.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = $"SELECT {DeviceCols} FROM CLASSICNEW.MOBILE_DEVICE WHERE DEVICE_KEY = :k";
        cmd.Parameters.Add("k", OracleDbType.Varchar2).Value = DeviceKey(deviceId);
        using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? MapDevice(r) : null;
    }

    public async Task<List<DeviceRow>> ListByCustomer(long ctrlId, CancellationToken ct = default)
    {
        using var con = new OracleConnection(_cs);
        await con.OpenAsync(ct);
        using var cmd = con.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = $"SELECT {DeviceCols} FROM CLASSICNEW.MOBILE_DEVICE WHERE CTRL_ID = :c ORDER BY ACTIVATED_ON DESC";
        cmd.Parameters.Add("c", OracleDbType.Int64).Value = ctrlId;
        using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<DeviceRow>();
        while (await r.ReadAsync(ct)) list.Add(MapDevice(r));
        return list;
    }

    // a renewal; newSecret != null = a reset: the secret is replaced and the epoch raised (the old secret stops working)
    public async Task<bool> Touch(string deviceKey, string? newSecret, CancellationToken ct = default)
    {
        using var con = new OracleConnection(_cs);
        await con.OpenAsync(ct);
        using var cmd = con.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = newSecret == null
            ? "UPDATE CLASSICNEW.MOBILE_DEVICE SET LAST_RENEWED = SYSDATE WHERE DEVICE_KEY = :k"
            : "UPDATE CLASSICNEW.MOBILE_DEVICE SET LAST_RENEWED = SYSDATE, SECRET_HASH = :s, RESET_EPOCH = NVL(RESET_EPOCH, 0) + 1 WHERE DEVICE_KEY = :k";
        if (newSecret != null) cmd.Parameters.Add("s", OracleDbType.Varchar2).Value = SecretHash(newSecret);
        cmd.Parameters.Add("k", OracleDbType.Varchar2).Value = deviceKey;
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> SetStatus(string deviceId, bool active, CancellationToken ct = default)
    {
        using var con = new OracleConnection(_cs);
        await con.OpenAsync(ct);
        using var cmd = con.CreateCommand();
        cmd.BindByName = true;
        cmd.CommandText = "UPDATE CLASSICNEW.MOBILE_DEVICE SET STATUS = :s WHERE DEVICE_KEY = :k";
        cmd.Parameters.Add("s", OracleDbType.Varchar2).Value = active ? "A" : "B";
        cmd.Parameters.Add("k", OracleDbType.Varchar2).Value = DeviceKey(deviceId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // never throws: a failing log must not stop a sign-in
    public async Task Audit(string evt, long? ctrlId, string? deviceId, string? ip, string result, string? detail = null)
    {
        try
        {
            using var con = new OracleConnection(_cs);
            await con.OpenAsync();
            using var cmd = con.CreateCommand();
            cmd.BindByName = true;
            cmd.CommandText = "INSERT INTO CLASSICNEW.MOBILE_AUDIT (AUD_ID, EVENT, CTRL_ID, DEVICE_KEY, IP, RESULT, DETAIL) VALUES (SEQ_MOBILE_AUDIT.NEXTVAL, :e, :c, :k, :ip, :r, :d)";
            cmd.Parameters.Add("e", OracleDbType.Varchar2).Value = evt;
            cmd.Parameters.Add("c", OracleDbType.Int64).Value = (object?)ctrlId ?? DBNull.Value;
            cmd.Parameters.Add("k", OracleDbType.Varchar2).Value = deviceId == null ? DBNull.Value : DeviceKey(deviceId);
            cmd.Parameters.Add("ip", OracleDbType.Varchar2).Value = (object?)ip ?? DBNull.Value;
            cmd.Parameters.Add("r", OracleDbType.Varchar2).Value = result;
            cmd.Parameters.Add("d", OracleDbType.Varchar2).Value = detail == null ? DBNull.Value : detail[..Math.Min(detail.Length, 200)];
            await cmd.ExecuteNonQueryAsync();
        }
        catch { }
    }
}

// Counts failures per key (device + address) in memory: 5 failures lock that key for 15 minutes. Keyed by device / address, never by the shared
// app login, so one noisy phone cannot lock out the others.
public class FailGate
{
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Fails, DateTime Until)> _m = new();
    readonly int _max; readonly TimeSpan _lock;
    public FailGate(int max = 5, int lockMinutes = 15) { _max = max; _lock = TimeSpan.FromMinutes(lockMinutes); }
    public bool IsLocked(string key) => _m.TryGetValue(key, out var v) && v.Until > DateTime.UtcNow;
    public void Fail(string key) => _m.AddOrUpdate(key, _ => (1, DateTime.MinValue), (_, v) =>
    {
        var n = (v.Until != DateTime.MinValue && v.Until <= DateTime.UtcNow) ? 1 : v.Fails + 1;   // an old lock has run out: count again
        return (n, n >= _max ? DateTime.UtcNow + _lock : DateTime.MinValue);
    });
    public void Clear(string key) => _m.TryRemove(key, out _);
}
