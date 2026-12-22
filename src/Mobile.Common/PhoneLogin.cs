using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Mobile.Common;

// Phone activation and login (agreed 08-Dec-2026, docs\Mobile-Activation-API-Changes.docx). Pure functions so they can be unit-tested.

// The Phone ID kept in the client's USER_JAG is encrypted: HMAC-SHA256 of the normalised Phone ID with the client's own key
// (DataApi__PhoneIdKey), 64 upper-case hex characters. Same phone = same value, so API 2 compares without decrypting.
// Oracle gives the same value: RAWTOHEX(DBMS_CRYPTO.MAC(UTL_I18N.STRING_TO_RAW(phone_key,'AL32UTF8'), DBMS_CRYPTO.HMAC_SH256,
// UTL_I18N.STRING_TO_RAW(key,'AL32UTF8'))) - see sql\15_client_phone_login.sql.
public static class PhoneIds
{
    public const int MinKeyLength = 32;

    // "F2FF 51F2-157f:814D" -> "F2FF51F2157F814D" (the same normalisation as API 1 and MobileKeyManager)
    public static string Key(string? phoneId) => DeviceRepository.DeviceKey(phoneId ?? "");

    public static string Hmac(string phoneId, string key)
    {
        if (string.IsNullOrEmpty(key) || key.Length < MinKeyLength) throw new InvalidOperationException($"DataApi:PhoneIdKey must be at least {MinKeyLength} characters.");
        return Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(Key(phoneId))));
    }

    // the value to look for in USER_JAG's phone column: Hmac (default) or Plain (test databases: the Phone ID in clear, normalised)
    public static string Stored(string phoneId, string format, string key) =>
        format.Equals("Plain", StringComparison.OrdinalIgnoreCase) ? Key(phoneId) : Hmac(phoneId, key);
}

// The phone's secret key, encrypted for MOBILE_CONTROL.SECRET_ENC (AES-256-GCM). Written by API 1 only when Gateway__SecretEncKey is set;
// read back only by Classic Staff Master's Decode button. SECRET_HASH stays the value API 1 checks.
public static class SecretVault
{
    const string Purpose = "mobile-device-secret-v1";
    public static string Seal(string key, string secret) => "s1." + Gcm.Seal(key, Purpose, Encoding.UTF8.GetBytes(secret));
    // null = not ours, changed, or another key
    public static string? Open(string key, string? sealedSecret)
    {
        if (string.IsNullOrEmpty(sealedSecret) || !sealedSecret.StartsWith("s1.")) return null;
        var plain = Gcm.Open(key, Purpose, sealedSecret[3..]);
        return plain == null ? null : Encoding.UTF8.GetString(plain);
    }
}

// One ERP user can have several phones (agreed 22-Dec-2026): USER_JAG.PHONE_ID holds the stored values (64-character HMAC each) separated by
// commas. A single value (the old one-phone-per-user form) is a list of one, so nothing existing needs changing; the column must be wide
// enough (VARCHAR2(1000) = 15 phones). Pure functions, shared by API 2 (the SQL test) and Classic Staff Master (add / take off one phone).
public static class PhoneList
{
    public const string Separator = ",";
    public const int ColumnLength = 1000;

    static readonly char[] Seps = { ',', ';' };

    // the phones in a stored value, normalised (upper case, no spaces / dashes / colons), without duplicates
    public static List<string> Split(string? value) =>
        (value ?? "").Split(Seps, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(PhoneIds.Key).Where(k => k.Length > 0).Distinct().ToList();

    public static List<string> Merge(IEnumerable<string?> values) => values.SelectMany(Split).Distinct().ToList();

    // null = no phone left (the column is then set to NULL)
    public static string? Join(IEnumerable<string> phones) { var l = phones.ToList(); return l.Count == 0 ? null : string.Join(Separator, l); }

    public static bool Contains(string? value, string phone) => Split(value).Contains(PhoneIds.Key(phone));

    // the value with this phone added (kept if already there)
    public static string Add(string? value, string phone) => Join(Split(value).Append(PhoneIds.Key(phone)).Distinct())!;

    // the value without this phone; null = nothing left
    public static string? Remove(string? value, string phone) { var k = PhoneIds.Key(phone); return Join(Split(value).Where(p => p != k)); }

    // SQL: the column (comma separated) holds the phone bound as :ph (give it as PhoneIds.Key). Same cleaning of the column as before, so old single values match too.
    public static string SqlHas(string column) =>
        $"INSTR(',' || UPPER(REPLACE(REPLACE(REPLACE(REPLACE(TRIM({column}), ' ', ''), '-', ''), ':', ''), ';', ',')) || ',', ',' || :ph || ',') > 0";
}

// The phone's registration in the client's USER_JAG (Classic Staff Master > Register at client). Only validated identifiers in the text.
public static class UserJagPhone
{
    static string T(string schema, string table) => Ident.Need(schema, "schema") + "." + Ident.Need(table, "table");

    public static BuiltQuery UserExists(string schema, string user) =>
        new($"SELECT COUNT(*) FROM {T(schema, "USER_JAG")} WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u)", new() { ["u"] = user });

    // the users that already have this phone (the stored, encrypted value)
    public static BuiltQuery UsersWithPhone(string schema, string column, string stored) =>
        new($"SELECT DISTINCT UPPER(TRIM(USER_ORA)) FROM {T(schema, "USER_JAG")} WHERE {PhoneList.SqlHas(Ident.Need(column, "phone column"))}",
            new() { ["ph"] = PhoneIds.Key(stored) });

    // the phone the user has now
    public static BuiltQuery PhoneOf(string schema, string column, string user) =>
        new($"SELECT DISTINCT TRIM({Ident.Need(column, "phone column")}) FROM {T(schema, "USER_JAG")} WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u)", new() { ["u"] = user });

    // 1 = every active user-login row of this database has PhoneCheck=Machine (phones are checked in M_MACHINE only); 0 / null = not
    public static BuiltQuery CheckedByMachine(string schema) =>
        new($"SELECT MIN(CASE WHEN UPPER(OPTIONS) LIKE '%PHONECHECK=MACHINE%' THEN 1 ELSE 0 END) FROM {T(schema, "MOBILE_MASTER_CONFIG")} " +
            "WHERE ITEM_KEY = 'user-login' AND ACTIVE = 'Y'", new());

    // stored = the encrypted value (PhoneIds.Stored); null = remove the phone from the user
    public static BuiltQuery SetPhone(string schema, string column, string user, string? stored) =>
        new($"UPDATE {T(schema, "USER_JAG")} SET {Ident.Need(column, "phone column")} = :ph WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u)",
            new() { ["ph"] = stored, ["u"] = user });
}

// Before a SetPhone update: locks exactly the rows it will change, waiting at most a few seconds. Without it the update waits for ever when
// another session (SQL Developer, an ERP screen) has changed the row and not committed.
public static class RowLock
{
    public const int WaitSeconds = 5;

    // "UPDATE T SET C = :ph WHERE ..." -> "SELECT 1 FROM T WHERE ... FOR UPDATE WAIT 5", with the binds of the WHERE part only
    public static BuiltQuery For(BuiltQuery update)
    {
        var m = System.Text.RegularExpressions.Regex.Match(update.Sql, @"^UPDATE (\S+) SET \S+ = :ph (WHERE .+)$");
        if (!m.Success) throw new InvalidOperationException("Not a SetPhone update.");
        return new($"SELECT 1 FROM {m.Groups[1].Value} {m.Groups[2].Value} FOR UPDATE WAIT {WaitSeconds}",
            update.Binds.Where(b => b.Key != "ph").ToDictionary(b => b.Key, b => b.Value));
    }

    // ORA-30006 (wait time over) / ORA-00054 (busy)
    public static bool IsBusy(int oracleError) => oracleError is 30006 or 54;
}

// The columns that receive the stored Phone ID must be long enough: the encrypted value is 64 characters (HMAC-SHA256 in hex).
// Checked by Classic Staff Master before it writes, so a short column is named before anything changes (instead of ORA-12899).
public static class PhoneColumnSize
{
    // type and maximum length of one column (no row = no such column)
    public static BuiltQuery Of(string schema, string table, string column) =>
        new("SELECT DATA_TYPE, CHAR_LENGTH FROM ALL_TAB_COLUMNS WHERE OWNER = :o AND TABLE_NAME = :t AND COLUMN_NAME = :c",
            new() { ["o"] = Ident.Need(schema, "schema").ToUpperInvariant(), ["t"] = Ident.Need(table, "table").ToUpperInvariant(),
                    ["c"] = Ident.Need(column, "column").ToUpperInvariant() });

    // null = fine; otherwise what is wrong and the statement that fixes it. stored = the value about to be written.
    // stored = the value about to be written (USER_JAG: the user's whole list of phones, with fixLength PhoneList.ColumnLength)
    public static string? Problem(string schema, string table, string column, string? dataType, int length, string stored, int fixLength = 100)
    {
        var name = $"{schema}.{table}.{column}".ToUpperInvariant();
        var fix = $"ALTER TABLE {schema.ToUpperInvariant()}.{table.ToUpperInvariant()} MODIFY ({column.ToUpperInvariant()} VARCHAR2({fixLength}));";
        if (dataType == null) return $"{name} does not exist.";
        if (dataType is not ("VARCHAR2" or "NVARCHAR2" or "CHAR" or "NCHAR")) return $"{name} is {dataType}: it must be text.\n\n{fix}";
        if (length < stored.Length)
            return $"{name} holds {length} characters; the encrypted Phone ID needs {stored.Length}.\n\n" +
                   $"Run sql\\15_client_phone_login.sql again, or as {schema.ToUpperInvariant()} / a DBA:\n{fix}";
        return null;
    }
}

// The phone in the client's machine master (M_MACHINE in the company schema; sql\07_machine_check.sql): PHONE_ID ENCRYPTED like USER_JAG (PhoneIds.Stored; the
// caller passes the value, plain only with the machine item OPTIONS PhoneFormat=Plain) on the machine row (CODE, MAC_DESC) of the phone's LOCA (+ UNIT in MVC). The row must already exist; only PHONE_ID changes.
// hasLoca / hasUnit: whether the table has those columns (VB schemas may not); the values come from the phone's MOBILE_CONTROL row.
public static class MachinePhone
{
    public record Scope(string? Loca, string? Unit);

    static string T(string schema) => Ident.Need(schema, "schema") + ".M_MACHINE";

    // TRIM: in a CHAR column the value is padded with spaces, and a bound VARCHAR2 value then never matches (a typed literal would)
    static (string Sql, Dictionary<string, object?> Binds) Where(Scope s, Dictionary<string, object?> binds)
    {
        var w = "";
        if (s.Loca != null) { w += " AND TRIM(LOCA) = :loca"; binds["loca"] = s.Loca; }
        if (s.Unit != null) { w += " AND TRIM(UNIT) = :unit"; binds["unit"] = s.Unit; }
        return (w, binds);
    }

    public static Scope ScopeFor(ControlRow phone, bool hasLoca, bool hasUnit) =>
        new(hasLoca && !string.IsNullOrWhiteSpace(phone.Loca) ? phone.Loca.Trim() : null,
            hasUnit && phone.Mode == AppMode.MVC ? phone.Unit!.Trim() : null);

    public static BuiltQuery Columns(string schema) =>
        new("SELECT COLUMN_NAME FROM ALL_TAB_COLUMNS WHERE OWNER = UPPER(:o) AND TABLE_NAME = 'M_MACHINE' AND COLUMN_NAME IN ('LOCA','UNIT','PHONE_ID','CODE','MAC_DESC')",
            new() { ["o"] = Ident.Need(schema, "schema") });

    // the machines of the phone's LOCA / UNIT: code, description, phone now on it
    public static BuiltQuery List(string schema, Scope s)
    {
        var (w, b) = Where(s, new());
        return new($"SELECT TRIM(CODE), TRIM(MAC_DESC), TRIM(PHONE_ID) FROM {T(schema)} WHERE 1 = 1{w} ORDER BY CODE", b);
    }

    // machines of that LOCA / UNIT that already carry this phone (written with or without spaces / dashes / colons)
    public static BuiltQuery WithPhone(string schema, Scope s, string phoneKey)
    {
        var (w, b) = Where(s, new() { ["ph"] = phoneKey });
        return new($"SELECT TRIM(CODE) FROM {T(schema)} WHERE UPPER(REPLACE(REPLACE(REPLACE(TRIM(PHONE_ID), ' ', ''), '-', ''), ':', '')) = :ph{w}", b);
    }

    // phoneKey null = take the phone off that machine
    public static BuiltQuery SetPhone(string schema, Scope s, string code, string? phoneKey)
    {
        var (w, b) = Where(s, new() { ["ph"] = phoneKey, ["code"] = code });
        return new($"UPDATE {T(schema)} SET PHONE_ID = :ph WHERE TRIM(CODE) = :code{w}", b);
    }
}

// How the client's ERP stores the USER_JAG password (user-login item OPTIONS PasswordFormat). Constant-time compares; nothing is logged.
public static class PasswordCheck
{
    public static readonly string[] Formats = { "Plain", "PlainIgnoreCase", "Sha256Hex", "Pbkdf2", "ClassicErp" };

    public static bool IsKnown(string format) => Formats.Contains(format, StringComparer.OrdinalIgnoreCase);

    // user = the user's USER_ORA as stored (only ClassicErp needs it: the ERP's key is made from the user name)
    public static bool Verify(string format, string typed, string? stored, string? user = null)
    {
        if (string.IsNullOrEmpty(typed) || string.IsNullOrEmpty(stored)) return false;
        static bool Eq(string a, string b) =>
            CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
        // ClassicErp: stored = USER_JAG.ACCESS_STR exactly as read (not trimmed: spaces are part of the code)
        if (format.Equals("ClassicErp", StringComparison.OrdinalIgnoreCase))
            return user != null && ClassicErpPassword.Decode(user, stored) is { } word && Eq(typed, word);
        stored = stored.Trim();
        switch (format.ToUpperInvariant())
        {
            case "PLAIN": return Eq(typed, stored);
            case "PLAINIGNORECASE": return Eq(typed.ToUpperInvariant(), stored.ToUpperInvariant());
            case "SHA256HEX": return Eq(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(typed))), stored.ToUpperInvariant());
            case "PBKDF2": return Hashing.VerifyPassword(typed, stored);
            default: throw new InvalidOperationException($"Unknown PasswordFormat '{format}' (use {string.Join(", ", Formats)}).");
        }
    }
}

// The Classic ERP password (PasswordFormat=ClassicErp): the same method as the ERP's own sign-in
// (ClassicERPCoreAPI Services\User\UserService.Authenticate). USER_JAG.ACCESS_STR holds the 10-character password, each character shifted
// by a number made from the user name (USER_ORA, padded to 10). Decoding it gives the password, which is compared with the one typed.
// Characters above 127 follow the Windows ANSI code page (1252), as VB's Asc / Chr do on the ERP servers.
public static class ClassicErpPassword
{
    static readonly Encoding Ansi = CreateAnsi();
    static Encoding CreateAnsi() { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(1252); }

    static int Asc(char c) => c < 128 ? c : Ansi.GetBytes(new[] { c })[0];
    static char? Chr(int n) => n switch { < 0 or > 255 => null, < 128 => (char)n, _ => Ansi.GetChars(new[] { (byte)n })[0] };

    // the 10 shift values for a user (RAND1 in the ERP)
    static decimal[] Shifts(string user)
    {
        var x = user.PadRight(10);
        decimal seed = 0; int mult = 1;
        for (var i = 0; i <= 9; i++) { seed += (Asc(x[i]) - 'A') * mult; mult *= 5; }
        var r = new decimal[10];
        for (var i = 0; i <= 9; i++)
        {
            r[i] = Math.Round(seed * 7137421) + 21132487;
            r[i] -= Math.Floor(r[i] / 10000000) * 10000000;
            r[i] = Math.Floor(r[i] / 100000);
            seed += 1;
        }
        return r;
    }

    // the password held in ACCESS_STR, or null when it cannot be decoded (too short, or a character out of range: the ERP refuses those too)
    public static string? Decode(string user, string? accessStr)
    {
        if (string.IsNullOrEmpty(user) || accessStr == null || accessStr.Length < 10) return null;
        var r = Shifts(user);
        var sb = new StringBuilder(10);
        for (var i = 0; i <= 9; i++)
        {
            if (Chr(Convert.ToInt32(Asc(accessStr[i]) - r[i])) is not { } ch) return null;
            sb.Append(ch);
        }
        return sb.ToString().Trim();
    }

    // the ACCESS_STR the ERP would store for this user and password (for tests and for setting a password from Classic tools)
    public static string? Encode(string user, string password)
    {
        if (string.IsNullOrEmpty(user) || password.Length > 10) return null;
        var p = password.PadRight(10); var r = Shifts(user);
        var sb = new StringBuilder(10);
        for (var i = 0; i <= 9; i++)
        {
            if (Chr(Convert.ToInt32(Asc(p[i]) + r[i])) is not { } ch) return null;
            sb.Append(ch);
        }
        return sb.ToString();
    }
}

// The accepted APK API keys of API 1 (Gateway__ApkKeys), one per APK release: "2.1.0=key1;2.2.0=key2". Removing a release's key shuts that
// release out. A value without "name=" is accepted under the name "default".
public static class ApkKeys
{
    public static Dictionary<string, string> Parse(string? setting)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (setting ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=', 2);
            var (name, key) = kv.Length == 2 && kv[0].Trim().Length > 0 ? (kv[0].Trim(), kv[1].Trim()) : ("default", part);
            if (key.Length >= 16) d[name.Length > 20 ? name[..20] : name] = key;
        }
        return d;
    }

    // the release name whose key this is, or null. Every key is compared (constant time each), so timing does not tell which one matched.
    public static string? Match(IReadOnlyDictionary<string, string> keys, string? given)
    {
        string? found = null;
        var g = SHA256.HashData(Encoding.UTF8.GetBytes(given ?? ""));
        foreach (var (name, key) in keys)
            if (CryptographicOperations.FixedTimeEquals(g, SHA256.HashData(Encoding.UTF8.GetBytes(key))) && !string.IsNullOrEmpty(given)) found = name;
        return found;
    }
}

// Transaction date rule (agreed): Mobile Date - MaxDaysBack <= Transaction Date <= Mobile Date (dates only, the time is ignored), and the
// phone's date-time may not be ahead of the server by more than a few minutes.
public static class TransactionDateRule
{
    public const int ClockToleranceMinutes = 10;

    // null = fine; otherwise the error for the row
    public static string? Check(DateTime transDate, DateTime mobileDateTime, int maxDaysBack)
    {
        var to = mobileDateTime.Date; var from = to.AddDays(-maxDaysBack);
        if (transDate.Date < from || transDate.Date > to)
            return $"transdate: must be between {from.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)} and {to.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)} " +
                   $"(up to {maxDaysBack} days before the mobile date).";
        return null;
    }

    public static string? ClockAhead(DateTime mobileDateTime, DateTime serverNow) =>
        mobileDateTime > serverNow.AddMinutes(ClockToleranceMinutes)
            ? "u_entdt: the phone's date-time is ahead of the server. Correct the phone's date and time." : null;
}

// USER_SCHEMA_LINK rule (agreed): no rows for the user (LOCA, module) = all units; rows = only those UNITs. MVC: the phone's UNIT must be one of them.
public static class UnitAccess
{
    public const string All = "ALL";

    public static (bool Allowed, List<string> Units) Decide(IEnumerable<string?> linkUnits, ControlRow row)
    {
        var units = linkUnits.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u!.Trim().ToUpperInvariant()).Distinct().OrderBy(u => u).ToList();
        if (units.Count == 0) return (true, new List<string> { All });
        if (row.Mode == AppMode.MVC && !units.Contains(row.Unit!.Trim().ToUpperInvariant())) return (false, units);
        return (true, units);
    }
}
