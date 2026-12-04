using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Mobile.Common;

// API 1 - the one central address the phone is given. It returns "appConfig" - the JSON the app saves as its config file: the API 2
// address and every API 2 end point, the company details, and the access token for API 2. It holds NO database connection (no host, port,
// service, user or password): API 2 connects with the database login in its own settings. From then on the app reads its saved file and
// calls API 2 directly.
//
// Every customer's APK carries the SAME app login / password / API key, so those only open the front gate of /activate. The customer and the
// phone are identified by a one-time ACTIVATION CODE the office issues (sql\11_device_activation.sql), then by the phone's own DEVICE SECRET:
//   POST /gateway/v1/activate   first time:  app login + x-device-id + x-activation-code  -> appConfig + deviceSecret
//   POST /gateway/v1/renew      every ~30 days / when refreshAfter is reached:  x-device-id + x-device-secret  -> appConfig
//   POST /gateway/v1/reset      the app lost / doubts its file:  x-device-id + x-device-secret  -> appConfig + NEW deviceSecret (the old one stops working)
//   POST /gateway/v1/provision  older apps: the company's own login / password / API key (one login per company)
//   admin (x-admin-key): POST /gateway/v1/admin/activation-code, POST /gateway/v1/admin/device-status, GET /gateway/v1/admin/devices?ctrlId=
// Settings (environment variables preferred):
//   Gateway__ConnectionString   Oracle connection to CLASSICNEW (MOBILE_CONTROL, MOBILE_DEVICE, MOBILE_ACTIVATION, MOBILE_AUDIT)
//   Gateway__ConfigKey          seals the access token; the SAME key is set on every API 2 (>= 32 characters)
//   Gateway__AppUser / Gateway__AppPassword / Gateway__AppApiKey   the login built into the APK (front gate of /activate; not a secret)
//   Gateway__AppApiKeyPrevious  optional: the app key before the last rotation (remove it once every APK has the new one)
//   Gateway__AdminKey           (>= 24 characters) opens the admin end points; not set = they do not exist
//   Gateway__AdminAllowedIps    comma separated addresses the admin end points accept (empty = the server itself only)
//   Gateway__MaxTokenHours      the longest an access token lives (default 24). A blocked company / phone loses API 2 access when the token ends.
//   Gateway__Api2Scheme         http (default) | https;  Gateway__EnableSwagger  true | false
var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService();   // runs as a Windows service when started by the service manager; an ordinary console program otherwise
var cfg = builder.Configuration.GetSection("Gateway");
var cs = cfg["ConnectionString"] ?? throw new InvalidOperationException("Gateway:ConnectionString is not set.");
var sealer = new ConfigSealer(cfg["ConfigKey"] ?? "");
var maxTokenHours = double.TryParse(cfg["MaxTokenHours"], System.Globalization.CultureInfo.InvariantCulture, out var mh) && mh is >= 0.25 and <= 24 * 31 ? mh : 24;
var scheme = cfg["Api2Scheme"] is "https" ? "https" : "http";
var repo = new ControlRepository(cs);
var devices = new DeviceRepository(cs);
var gate = new FailGate();            // failures per device + address (never per the shared app login): 5 = locked 15 minutes
var gateIp = new FailGate(50, 15);    // failures per address alone: a high limit, because many phones can share one carrier address
string appUser = cfg["AppUser"] ?? "", appPass = cfg["AppPassword"] ?? "", appKey = cfg["AppApiKey"] ?? "";
string appKeyPrev = cfg["AppApiKeyPrevious"] ?? "";   // the key before the last rotation: both work until it is removed, so old APKs keep activating
var adminKey = (cfg["AdminKey"] ?? "").Length >= 24 ? cfg["AdminKey"]! : null;
// addresses the admin end points may be called from (comma separated); empty = only from the server itself (localhost)
var adminIps = (cfg["AdminAllowedIps"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("provision", http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});
builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);
// Swagger UI at /swagger; off unless Gateway__EnableSwagger=true (keep it off on the public server)
var swagger = string.Equals(cfg["EnableSwagger"], "true", StringComparison.OrdinalIgnoreCase);
if (swagger) { builder.Services.AddEndpointsApiExplorer(); builder.Services.AddSwaggerGen(o => o.OperationFilter<Mobile.Gateway.ProvisionHeaders>()); }

var app = builder.Build();
if (swagger) { app.UseSwagger(); app.UseSwaggerUI(); }
app.UseRateLimiter();
var log = app.Logger;

app.MapGet("/health", () => Results.Json(new { status = "ok", service = "Mobile.Gateway" }));

static bool Same(string a, string b) =>
    CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "?";

// POST /gateway/v1/provision   headers: x-username, x-password, x-api-key, x-device-id        (older apps: one login per company)
// MOBILE_CONTROL.PHONE_ID blank = all the company's phones may sign in; filled = only that one phone (403 otherwise). Each phone is
// checked by API 2 against the customer's machine master (M_MACHINE) when it asks for API 2's token.
app.MapPost("/gateway/v1/provision", async (HttpContext c, CancellationToken ct) =>
{
    var h = c.Request.Headers;
    string user = h["x-username"].ToString().Trim(), pass = h["x-password"].ToString(), key = h["x-api-key"].ToString().Trim(), device = h["x-device-id"].ToString().Trim();
    if (user.Length is 0 or > 30 || pass.Length is 0 or > 200 || key.Length is 0 or > 100 || device.Length is 0 or > 60)
        return Results.Json(new { success = false, message = "Send x-username, x-password, x-api-key and x-device-id as headers." }, statusCode: 400);

    const string bad = "Login, password or API key is incorrect, or the mobile access is not active.";
    var row = await repo.FindActiveByUser(user, ct);
    // password and key are always both verified, so timing does not tell which part was wrong
    var okPass = Hashing.VerifyPassword(pass, row?.PasswordHash);
    var okKey = Hashing.VerifyApiKey(key, row?.ApiKeyHash);
    if (row == null || !okPass || !okKey || !row.IsCurrent(DateTime.Today))
    {
        log.LogWarning("Provision refused for {User} from {Ip}", user, Ip(c));
        return Results.Json(new { success = false, message = bad }, statusCode: 401);
    }
    // PHONE_ID blank = any phone of the company (API 2 checks each phone in M_MACHINE); filled = only that phone
    if (!ControlRepository.DeviceAllowed(row, device))
    {
        log.LogWarning("Provision refused for {User}: registered to a different device", user);
        return Results.Json(new { success = false, reason = "device-mismatch",
            message = "This login is registered to another phone. Ask the office to clear the device in MobileKeyManager." }, statusCode: 403);
    }
    log.LogInformation("Provisioned {User} -> control {Id} ({Mode})", user, row.CtrlId, row.Mode);
    return Results.Json(new { success = true, appConfig = BuildAppConfig(c, row, user, null) });
}).RequireRateLimiting("provision");

// POST /gateway/v1/activate   headers: x-username, x-password, x-api-key (the login built into the APK), x-device-id, x-activation-code
// The code is the office's one-time code for ONE customer; it decides which customer this phone belongs to.
app.MapPost("/gateway/v1/activate", async (HttpContext c, CancellationToken ct) =>
{
    var h = c.Request.Headers;
    string user = h["x-username"].ToString().Trim(), pass = h["x-password"].ToString(), key = h["x-api-key"].ToString().Trim(),
        device = h["x-device-id"].ToString().Trim(), code = h["x-activation-code"].ToString().Trim();
    if (appUser.Length == 0 || appPass.Length == 0 || appKey.Length == 0)
        return Results.Json(new { success = false, message = "Activation is not set up on this server." }, statusCode: 503);
    if (user.Length is 0 or > 60 || pass.Length is 0 or > 200 || key.Length is 0 or > 200 || device.Length is 0 or > 60 || code.Length is 0 or > 40 || DeviceRepository.DeviceKey(device).Length < 6)
        return Results.Json(new { success = false, message = "Send x-username, x-password, x-api-key, x-device-id and x-activation-code as headers." }, statusCode: 400);

    string ip = Ip(c), gk = DeviceRepository.DeviceKey(device) + "|" + ip;
    if (gate.IsLocked(gk) || gateIp.IsLocked(ip))
        return Results.Json(new { success = false, reason = "locked", message = "Too many wrong attempts. Try again in 15 minutes." }, statusCode: 429);

    const string bad = "The app login or the activation code is incorrect, already used, or expired. Ask the office for a new code.";
    // all three parts are always compared, so timing does not tell which one was wrong
    bool okApp = Same(user, appUser) & Same(pass, appPass) & (Same(key, appKey) | (appKeyPrev.Length > 0 && Same(key, appKeyPrev)));
    var r = okApp ? await devices.Activate(code, device, ip, ct) : new ActivateResult(ActivateStatus.BadCode);
    if (r.Status == ActivateStatus.BadCode)
    {
        gate.Fail(gk); gateIp.Fail(ip);
        await devices.Audit("activate", null, device, ip, "refused", okApp ? "bad code" : "bad app login");
        log.LogWarning("Activation refused for device {Dev} from {Ip}", DeviceRepository.DeviceKey(device), ip);
        return Results.Json(new { success = false, message = bad }, statusCode: 401);
    }
    if (r.Status == ActivateStatus.DeviceLimit)
    {
        await devices.Audit("activate", r.CtrlId, device, ip, "limit", "MAX_DEVICES reached");
        return Results.Json(new { success = false, reason = "device-limit",
            message = "This customer already has the largest number of phones allowed. Ask the office to block an old phone first." }, statusCode: 409);
    }
    var row = await repo.GetById(r.CtrlId, ct);
    if (row == null || !row.Active || !row.IsCurrent(DateTime.Today))
    {
        await devices.Audit("activate", r.CtrlId, device, ip, "refused", "customer not active");
        return Results.Json(new { success = false, message = "The mobile access of this customer is not active." }, statusCode: 403);
    }
    gate.Clear(gk);
    await devices.Audit("activate", row.CtrlId, device, ip, "ok", r.UserId);
    log.LogInformation("Activated device {Dev} -> control {Id}", DeviceRepository.DeviceKey(device), row.CtrlId);
    return Results.Json(new { success = true, appConfig = BuildAppConfig(c, row, row.UserId, r.Secret) });
}).RequireRateLimiting("provision");

// POST /gateway/v1/renew   headers: x-device-id, x-device-secret      (every ~30 days; the app does it by itself when refreshAfter is reached)
// POST /gateway/v1/reset   same headers; the response carries a NEW deviceSecret and the old one stops working
async Task<IResult> Renew(HttpContext c, bool reset, CancellationToken ct)
{
    string device = c.Request.Headers["x-device-id"].ToString().Trim(), secret = c.Request.Headers["x-device-secret"].ToString().Trim();
    string evt = reset ? "reset" : "renew", ip = Ip(c);
    if (device.Length is 0 or > 60 || secret.Length is 0 or > 100)
        return Results.Json(new { success = false, message = "Send x-device-id and x-device-secret as headers." }, statusCode: 400);
    string gk = DeviceRepository.DeviceKey(device) + "|" + ip;
    if (gate.IsLocked(gk)) return Results.Json(new { success = false, reason = "locked", message = "Too many wrong attempts. Try again in 15 minutes." }, statusCode: 429);

    var d = await devices.Find(device, ct);
    bool secretOk = d != null && Same(DeviceRepository.SecretHash(secret), d.SecretHash ?? "-");
    if (d == null || !secretOk)
    {
        gate.Fail(gk);
        await devices.Audit(evt, d?.CtrlId, device, ip, "refused", "unknown phone or wrong secret");
        // 401 with reason: the app deletes its file and shows the activation screen
        return Results.Json(new { success = false, reason = "device-unknown", message = "This phone is not activated. Ask the office for an activation code." }, statusCode: 401);
    }
    var row = await repo.GetById(d.CtrlId, ct);
    if (!d.Active || row == null || !row.Active || !row.IsCurrent(DateTime.Today))
    {
        await devices.Audit(evt, d.CtrlId, device, ip, "refused", !d.Active ? "phone blocked" : "customer not active");
        return Results.Json(new { success = false, reason = "blocked", message = "The mobile access of this phone or customer is blocked or expired." }, statusCode: 401);
    }
    gate.Clear(gk);
    var newSecret = reset ? DeviceRepository.NewSecret() : null;
    await devices.Touch(d.DeviceKey, newSecret, ct);
    await devices.Audit(evt, d.CtrlId, device, ip, "ok");
    return Results.Json(new { success = true, appConfig = BuildAppConfig(c, row, row.UserId, newSecret) });
}
app.MapPost("/gateway/v1/renew", (HttpContext c, CancellationToken ct) => Renew(c, false, ct)).RequireRateLimiting("provision");
app.MapPost("/gateway/v1/reset", (HttpContext c, CancellationToken ct) => Renew(c, true, ct)).RequireRateLimiting("provision");

// ---- admin (the office): only exists when Gateway__AdminKey is set ----
// both must hold: the call comes from an allowed address AND carries the admin key
bool IsAdmin(HttpContext c)
{
    var from = c.Connection.RemoteIpAddress;
    bool addressOk = from != null && (adminIps.Length == 0 ? System.Net.IPAddress.IsLoopback(from) : adminIps.Contains(from.ToString()) || adminIps.Contains(from.MapToIPv4().ToString()));
    return addressOk && adminKey != null && Same(c.Request.Headers["x-admin-key"].ToString(), adminKey);
}

// POST /gateway/v1/admin/activation-code   {"ctrlId":3,"userId":"optional","hours":48}   -> {"code":"XXXXX-XXXXX","expires":"..."} (shown once)
app.MapPost("/gateway/v1/admin/activation-code", async (HttpContext c, ActivationRequest req, CancellationToken ct) =>
{
    if (adminKey == null) return Results.NotFound();
    if (!IsAdmin(c)) { await devices.Audit("admin", null, null, Ip(c), "refused", "activation-code"); return Results.Json(new { success = false, message = "Not allowed." }, statusCode: 401); }
    var row = await repo.GetById(req.CtrlId, ct);
    if (row == null || !row.Active) return Results.Json(new { success = false, message = "Unknown or inactive customer." }, statusCode: 404);
    var hours = Math.Clamp(req.Hours ?? 48, 1, 168);
    var (code, expires) = await devices.CreateActivation(row.CtrlId, string.IsNullOrWhiteSpace(req.UserId) ? null : req.UserId.Trim(), hours, "admin", ct);
    await devices.Audit("admin", row.CtrlId, null, Ip(c), "ok", $"activation code for {hours} h");
    return Results.Json(new { success = true, customer = row.ClientName, code, expires });
}).RequireRateLimiting("provision");

// POST /gateway/v1/admin/device-status   {"deviceId":"...","active":false}   block or re-enable one phone
app.MapPost("/gateway/v1/admin/device-status", async (HttpContext c, DeviceStatusRequest req, CancellationToken ct) =>
{
    if (adminKey == null) return Results.NotFound();
    if (!IsAdmin(c)) return Results.Json(new { success = false, message = "Not allowed." }, statusCode: 401);
    var ok = await devices.SetStatus(req.DeviceId ?? "", req.Active, ct);
    var d = ok ? await devices.Find(req.DeviceId ?? "", ct) : null;
    await devices.Audit("admin", d?.CtrlId, req.DeviceId, Ip(c), ok ? "ok" : "unknown", req.Active ? "enabled" : "blocked");
    return ok ? Results.Json(new { success = true }) : Results.Json(new { success = false, message = "Unknown phone." }, statusCode: 404);
}).RequireRateLimiting("provision");

// GET /gateway/v1/admin/devices?ctrlId=3   the phones of one customer
app.MapGet("/gateway/v1/admin/devices", async (HttpContext c, long ctrlId, CancellationToken ct) =>
{
    if (adminKey == null) return Results.NotFound();
    if (!IsAdmin(c)) return Results.Json(new { success = false, message = "Not allowed." }, statusCode: 401);
    var list = await devices.ListByCustomer(ctrlId, ct);
    return Results.Json(new { success = true, devices = list.Select(d => new { d.DeviceId, d.UserId, d.Active, d.Epoch, d.ActivatedOn, d.LastRenewed }) });
}).RequireRateLimiting("provision");

// the config the app saves (used by provision, activate, renew and reset). deviceSecret != null = this response carries the phone's secret.
object BuildAppConfig(HttpContext c, ControlRow row, string user, string? deviceSecret)
{
    // the token lives the SHORTEST of: Gateway__MaxTokenHours, the company's TOKEN_MINUTES (> 0), the end of its valid-until day.
    // Short on purpose: it cannot be cancelled on API 2, so a blocked login is cut off when the app next asks API 1 for a new one.
    var now = DateTimeOffset.UtcNow;
    var expires = now.AddHours(maxTokenHours);
    if (row.Validity != null && new DateTimeOffset(row.Validity.Value.Date.AddDays(1)) < expires) expires = new DateTimeOffset(row.Validity.Value.Date.AddDays(1));
    if (row.TokenMinutes > 0 && now.AddMinutes(row.TokenMinutes) < expires) expires = now.AddMinutes(row.TokenMinutes);
    // refresh at 80% of the token's life, so a working app never meets an expired token
    var refreshAfter = now + (expires - now) * 0.8;

    var token = sealer.Seal(new ClientConfig
    {
        CtrlId = row.CtrlId, User = row.UserId, Company = row.ClientName, Mode = row.Mode.ToString(), Loca = row.Loca, Unit = row.Unit, MainUnit = row.MainUnit, DocYear = row.EffectiveDocYear,
        Schema = row.SchemaName, ValidFrom = row.ActiveDate, ValidTo = row.Validity, Iat = now.ToUnixTimeSeconds(), Exp = expires.ToUnixTimeSeconds()
    });
    var api2 = $"{scheme}://{row.IpAddress}:{row.HostedPort}";
    var api1 = $"{c.Request.Scheme}://{c.Request.Host}";

    // appConfig = the file the app saves and reads on every start. API calling details only - no database connection.
    // passwordEnc / apiKeyEnc are left empty: the app fills them with the password and API key the user typed, encrypted with the
    // phone's own key store (API 1 only has their hashes), so it can call API 1 again by itself when refreshAfter is reached.
    // An activated phone renews with deviceSecret instead (keep it in the Android Keystore / iOS Keychain, never in the file).
    return new
    {
        version = 4, issuedAt = now,
        userName = user, passwordEnc = "", apiKeyEnc = "",
        controlId = row.CtrlId, clientName = row.ClientName, mode = row.Mode.ToString(), loca = row.Loca, unit = row.Unit, docYear = row.EffectiveDocYear,
        api1 = new { baseUrl = api1, provision = "/gateway/v1/provision", activate = "/gateway/v1/activate", renew = "/gateway/v1/renew", reset = "/gateway/v1/reset" },
        deviceSecret,
        api2 = new
        {
            baseUrl = api2,
            // API 2's own key (MOBILE_CONTROL.API2_KEY = DataApi__ApiKey on that server). The app sends it with auth.token to
            // endpoints.token and gets API 2's access token, which every other API 2 call uses.
            apiKey = row.Api2Key,
            endpoints = new
            {
                token = "/mobile/v1/auth/token",
                // renews API 2's token without API 1 (headers x-api-key, x-device-id, Authorization: Bearer <current, even expired, API 2 token>)
                refresh = "/mobile/v1/auth/refresh",
                plan = "/mobile/v1/plan",
                masters = "/mobile/v1/masters/{key}",
                updateMaster = "/mobile/v1/masters/{key}/{id}",
                upload = "/mobile/v1/upload/{key}",
                faceRecognition = "/mobile/v1/face-recognition",
                faceConsent = "/mobile/v1/face-consent",
                importEye = "/mobile/v1/import-eye",
                deviceCheck = "/mobile/v1/auth/device-check",
                health = "/health"
            }
        },
        auth = new { header = "Authorization", scheme = "Bearer", token, appUserHeader = "x-app-user" },
        validFrom = row.ActiveDate, validTo = row.Validity, refreshAfter, tokenExpires = expires
    };
}

app.Run();

record ActivationRequest(long CtrlId, string? UserId, int? Hours);
record DeviceStatusRequest(string? DeviceId, bool Active);
