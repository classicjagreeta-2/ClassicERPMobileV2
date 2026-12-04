using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mobile.Common;

static class B64Url
{
    public static string Enc(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static byte[] Dec(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}

// AES-256-GCM helpers. The key is derived from a secret of at least 32 characters; every message gets its own random nonce and is authenticated
// (a changed byte makes it fail to open). "purpose" is bound into the message so a blob made for one use cannot be opened for another.
static class Gcm
{
    public static byte[] Key(string secret)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length < 32) throw new InvalidOperationException("An encryption key must be at least 32 characters.");
        return SHA256.HashData(Encoding.UTF8.GetBytes(secret));
    }

    public static string Seal(string secret, string purpose, byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length]; var tag = new byte[16];
        using var aes = new AesGcm(Key(secret), 16);
        aes.Encrypt(nonce, plain, cipher, tag, Encoding.ASCII.GetBytes(purpose));
        return B64Url.Enc(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    public static byte[]? Open(string secret, string purpose, string blob)
    {
        try
        {
            var all = B64Url.Dec(blob);
            if (all.Length < 29) return null;
            var plain = new byte[all.Length - 28];
            using var aes = new AesGcm(Key(secret), 16);
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain, Encoding.ASCII.GetBytes(purpose));
            return plain;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException) { return null; }
    }
}

// The access token API 1 issues and the phone sends to API 2 (Authorization: Bearer). It says WHO the phone is serving (company, mode,
// LOCA/UNIT, schema, expiry) and holds NO database connection: no host, port, service, user or password. API 2 connects with the database
// login in its own settings. Sealed (encrypted + signed) so the phone cannot read or change it.
public class ClientConfig
{
    public int V { get; set; } = 3;
    public long CtrlId { get; set; }
    public string Company { get; set; } = "";
    public string Mode { get; set; } = "VB";          // VB / MVC
    public string? Loca { get; set; }
    public string? Unit { get; set; }
    public string? MainUnit { get; set; }
    public string? DocYear { get; set; }
    public string Schema { get; set; } = "";          // the company's schema inside API 2's database (not a connection)
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    // the MOBILE_CONTROL login (USER_ID) that signed in to API 1. API 2 uses it as the signed-in user when the company has no
    // 'user-login' list. Null in tokens from API 1 builds before this field (older API 2 builds ignore it).
    public string? User { get; set; }
    // the ERP user API 2 has checked at the customer's end (user-login / user-schema-link) when it issued this token. Set only by API 2
    // (API 1's sign-in token never has it); null = the company has no ERP user check. API 2 re-checks it at every refresh.
    public string? AppUser { get; set; }
    public long Iat { get; set; }
    public long Exp { get; set; }                      // unix seconds

    public ControlRow ToControlRow() => new()
    {
        CtrlId = CtrlId, UserId = User ?? "", ClientName = Company, Loca = Loca, Unit = string.IsNullOrWhiteSpace(Unit) ? null : Unit, MainUnit = MainUnit, DocYear = DocYear,
        SchemaName = Schema, ConfigTable = "MOBILE_MASTER_CONFIG", Active = true, ActiveDate = ValidFrom, Validity = ValidTo
    };
}

// Who is named as the signed-in user on face / consent / attendance calls (header x-app-user), when the company has NO 'user-login'
// list: the MOBILE_CONTROL login from the token. The header may be left out; if it is sent it must be that same login.
public static class ControlLoginUser
{
    // (null, user) = fine; (status + message, "") = refuse
    public static ((int Status, string Message)? Error, string By) Resolve(string? header, string? controlUser)
    {
        var login = controlUser?.Trim() ?? "";
        if (login.Length == 0) return ((401, "Sign in to API 1 again (this sign-in does not name the mobile login)."), "");
        var sent = header?.Trim() ?? "";
        if (sent.Length > 0 && !sent.Equals(login, StringComparison.OrdinalIgnoreCase))
            return ((403, $"Only the mobile login {login} may use this app. Send x-app-user: {login}, or leave it out."), "");
        return (null, login);
    }
}

public class ConfigSealer
{
    // API 1's sign-in token ("c3.") and API 2's own access token ("a2.") are sealed with the same key but a different purpose,
    // so one can never be used as the other.
    public const string SignIn = "c3.", Api2Access = "a2.";
    readonly string _secret, _prefix, _purpose;
    public ConfigSealer(string secret, string prefix = SignIn)
    {
        Gcm.Key(secret);   // fails early on a short key
        _secret = secret; _prefix = prefix;
        _purpose = prefix == Api2Access ? "mobile-api2-access-v1" : "mobile-config-v3";
    }

    public string Seal(ClientConfig c) => _prefix + Gcm.Seal(_secret, _purpose, JsonSerializer.SerializeToUtf8Bytes(c));

    // (config, null) when valid; (null, reason) when not: "invalid" (not made by us / changed / other kind of token) or "expired"
    // allowExpired: an expired but genuine token is still returned (API 2's refresh call decides by its own rules)
    public (ClientConfig? Config, string? Problem) Open(string? blob, DateTimeOffset? now = null, bool allowExpired = false)
    {
        if (string.IsNullOrEmpty(blob) || blob.Length > 8192 || !blob.StartsWith(_prefix)) return (null, "invalid");
        var plain = Gcm.Open(_secret, _purpose, blob[3..]);
        if (plain == null) return (null, "invalid");
        ClientConfig? c;
        try { c = JsonSerializer.Deserialize<ClientConfig>(plain); } catch (JsonException) { return (null, "invalid"); }
        if (c == null || c.V != 3) return (null, "invalid");
        if (!allowExpired && c.Exp < (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds()) return (null, "expired");
        return (c, null);
    }
}

// API 2's own token lifetime. Iat in the token = when the phone last signed in to API 1; it is NOT changed by API 2's refresh, so the
// phone must sign in to API 1 again every SignInMaxDays (that is when a company blocked centrally is stopped).
public static class Api2Tokens
{
    // the end of the company's validity day (local server time), or null when it has no end date
    public static DateTimeOffset? ValidityEnd(ClientConfig c) => c.ValidTo == null ? null : new DateTimeOffset(c.ValidTo.Value.Date.AddDays(1));

    // the latest moment API 2 may still refresh this phone without a new API 1 sign-in
    public static DateTimeOffset SignInRequiredBy(ClientConfig c, int signInMaxDays) => DateTimeOffset.FromUnixTimeSeconds(c.Iat).AddDays(signInMaxDays);

    // null = may refresh; otherwise the reason ("signin-required" or "company-expired")
    public static string? RefreshRefused(ClientConfig c, DateTimeOffset now, int signInMaxDays)
    {
        if (ValidityEnd(c) is { } end && now >= end) return "company-expired";
        if (now >= SignInRequiredBy(c, signInMaxDays)) return "signin-required";
        return null;
    }

    // the new expiry: tokenHours from now, but never past the validity end or the sign-in deadline
    public static DateTimeOffset NextExpiry(ClientConfig c, DateTimeOffset now, double tokenHours, int signInMaxDays)
    {
        var exp = now.AddHours(tokenHours);
        if (ValidityEnd(c) is { } end && end < exp) exp = end;
        var deadline = SignInRequiredBy(c, signInMaxDays);
        return deadline < exp ? deadline : exp;
    }
}
