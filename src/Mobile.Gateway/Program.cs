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
// The phone is activated by Classic staff (Classic Staff Master: one MOBILE_CONTROL row per phone); the APK then identifies itself with only
// its API key and the Phone ID, and afterwards with the phone's own DEVICE SECRET:
//   POST /gateway/v1/activate   x-api-key (APK key) + x-device-id  -> appConfig (version 5) + deviceSecret, given ONCE  (= /activate-phone)
//   POST /gateway/v1/renew      every ~90 days / when refreshAfter is reached:  x-device-id + x-device-secret  -> appConfig
// Removed 09-Dec-2026 (older app only): /provision, /reset, /admin/activation-code, /admin/device-status, /admin/devices and the
// MOBILE_DEVICE / MOBILE_ACTIVATION phones. Phones are activated, blocked and re-issued in Classic Staff Master.
// Settings (environment variables preferred):
//   Gateway__ConnectionString   Oracle connection to CLASSICNEW (MOBILE_CONTROL). Refusals go to this program's log (MOBILE_AUDIT removed 09-Dec-2026)
//   Gateway__ConfigKey          seals the access token; the SAME key is set on every API 2 (>= 32 characters)
//   Gateway__MaxTokenHours      the longest an access token lives (default 24). A blocked company / phone loses API 2 access when the token ends.
//   Gateway__Api2Scheme         http (default) | https;  Gateway__EnableSwagger  true | false
//   Gateway__ApkKeys            the APK API keys accepted by /activate (and /activate-phone), one per release: 2.1.0=<key>;2.2.0=<key> (16+ characters each)
//   Gateway__RenewDays          phone activation: an activated phone renews every N days (default 90)
//   Gateway__SecretEncKey       optional (32+ characters): also store the phone's secret encrypted, for Classic Staff Master's Decode button
//                               (the same key goes into its appsettings.json). Not set = only the hash is stored.
// Phone activation (agreed 08-Dec-2026, sql\14_phone_activation.sql): Classic staff activate each phone manually (ONE MOBILE_CONTROL row
// per phone: USER_ID blank, PHONE_ID = the phone; the phone's user is in the client's USER_JAG, checked by API 2). Then:
//   POST /gateway/v1/activate        x-api-key (APK key) + x-device-id  -> appConfig (version 5) + deviceSecret, given ONCE
//   POST /gateway/v1/renew           x-device-id + x-device-secret     -> appConfig
// One API 1 for two databases (30-Dec-2026, optional): the settings above are PRODUCTION; set all three of these to serve the LAB as well.
//   Gateway__Lab__ConnectionString   the lab database
//   Gateway__Lab__ConfigKey          the SAME key as on the lab's API 2
//   Gateway__Lab__ApkKeys            the lab app's API key
// activate picks the database by the app's API key (by the Phone ID if both apps use the same key), renew by the phone's secret (GatewaySides).
var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService();   // runs as a Windows service when started by the service manager; an ordinary console program otherwise
var cfg = builder.Configuration.GetSection("Gateway");
var cs = cfg["ConnectionString"] ?? throw new InvalidOperationException("Gateway:ConnectionString is not set.");
var sealer = new ConfigSealer(cfg["ConfigKey"] ?? "");
var maxTokenHours = double.TryParse(cfg["MaxTokenHours"], System.Globalization.CultureInfo.InvariantCulture, out var mh) && mh is >= 0.25 and <= 24 * 31 ? mh : 24;
var scheme = cfg["Api2Scheme"] is "https" ? "https" : "http";
var repo = new ControlRepository(cs);
var gate = new FailGate();            // failures per device + address (never per the shared app login): 5 = locked 15 minutes
var gateIp = new FailGate(50, 15);    // failures per address alone: a high limit, because many phones can share one carrier address
// Phone activation (08-Dec-2026): the API keys built into the APK, one per release ("2.1.0=key;2.2.0=key"); removing one shuts that release out
var apkKeys = ApkKeys.Parse(cfg["ApkKeys"]);
// an activated phone renews at API 1 every RenewDays (default 90 = "within 3 months"), or earlier if its validity ends first
var renewDays = int.TryParse(cfg["RenewDays"], out var rd) && rd is >= 1 and <= 365 ? rd : 90;
// optional: also keep the phone's secret ENCRYPTED (MOBILE_CONTROL.SECRET_ENC) so Classic Staff Master can decode it; not set = hash only
var secretEncKey = (cfg["SecretEncKey"] ?? "").Length >= 32 ? cfg["SecretEncKey"]! : null;
// the databases served, production first
var sides = new List<Side> { new("production", repo, sealer, apkKeys) };
var lab = cfg.GetSection("Lab");
if (new[] { lab["ConnectionString"], lab["ConfigKey"], lab["ApkKeys"] }.Count(v => !string.IsNullOrWhiteSpace(v)) is var labSet and > 0)
{
    var labKeys = ApkKeys.Parse(lab["ApkKeys"]);
    if (labSet < 3 || labKeys.Count == 0) throw new InvalidOperationException("Gateway:Lab needs ConnectionString, ConfigKey and ApkKeys (16+ characters).");
    sides.Add(new("lab", new ControlRepository(lab["ConnectionString"]!), new ConfigSealer(lab["ConfigKey"]!), labKeys));
}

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

static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "?";

// (POST /gateway/v1/provision was removed: the company-login sign-in of the older app; the new APK uses /activate + /renew)

// POST /gateway/v1/activate         headers: x-api-key (the APK's key, Gateway__ApkKeys), x-device-id (the Phone ID). No body. Nothing else.
// POST /gateway/v1/activate-phone   the same call under its earlier name (kept so both paths work).
// The phone must have been activated by Classic staff (one MOBILE_CONTROL row with USER_ID blank and PHONE_ID = this phone, STATUS = 'Y'). The phone's secret
// key is given ONCE: a second call is refused (409) until Classic re-issues the activation (SECRET_HASH = NULL).
async Task<IResult> Activate(HttpContext c, CancellationToken ct)
{
    var h = c.Request.Headers;
    string key = h["x-api-key"].ToString().Trim(), device = h["x-device-id"].ToString().Trim(), ip = Ip(c);
    if (sides.All(x => x.Keys.Count == 0))
        return Results.Json(new { success = false, message = "Phone activation is not set up on this server (Gateway__ApkKeys)." }, statusCode: 503);
    if (key.Length is 0 or > 200 || device.Length is 0 or > 60 || DeviceRepository.DeviceKey(device).Length < 6)
        return Results.Json(new { success = false, message = "Send x-api-key and x-device-id (the Phone ID) as headers." }, statusCode: 400);
    string pk = DeviceRepository.DeviceKey(device), gk = pk + "|" + ip;
    if (gate.IsLocked(gk) || gateIp.IsLocked(ip))
        return Results.Json(new { success = false, reason = "locked", message = "Too many attempts. Try again in 15 minutes." }, statusCode: 429);

    var allowed = sides.Where(x => ApkKeys.Match(x.Keys, key) != null).ToList();   // two = both apps use this key
    if (allowed.Count == 0)
    {
        gate.Fail(gk); gateIp.Fail(ip);
        log.LogWarning("Activate refused for {Phone} ({Ip}): api-key-invalid", pk, ip);
        return Results.Json(new { success = false, reason = "api-key-invalid", message = "This version of the app is no longer accepted. Install the latest version." }, statusCode: 401);
    }
    var (side, row) = await GatewaySides.ByPhone(allowed, x => x.Repo.FindByPhone(device, ct), DateTime.Today);
    var release = ApkKeys.Match(side.Keys, key)!;
    if (row == null)
    {
        gate.Fail(gk);
        log.LogWarning("Phone {Phone} pressed Activate but is not activated ({Ip}, {Side})", pk, ip, side.Name);
        return Results.Json(new { success = false, reason = "not-activated", phoneId = pk,
            message = "This phone is not activated yet. Share the Phone ID with the Classic Leaf2Cup Team and press Activate after their approval." }, statusCode: 403);
    }
    if (!row.Active || !row.IsCurrent(DateTime.Today))
    {
        log.LogWarning("Activate refused for {Phone} ({Ip}): {Why}", pk, ip, row.Active ? "outside validity" : "blocked");
        return Results.Json(new { success = false, reason = "blocked", message = "The mobile access of this phone has been stopped. Contact the Classic Leaf2Cup Team." }, statusCode: 403);
    }
    if (row.SecretHash != null)
    {
        log.LogWarning("Activate refused for {Phone} ({Ip}): already-activated", pk, ip);
        return Results.Json(new { success = false, reason = "already-activated",
            message = "This phone has already been activated. Ask the Classic Leaf2Cup Team to reset the activation, then press Activate again." }, statusCode: 409);
    }
    var secret = DeviceRepository.NewSecret();
    var secretEnc = secretEncKey == null ? null : SecretVault.Seal(secretEncKey, secret);
    if (!await side.Repo.CollectSecret(row.CtrlId, DeviceRepository.SecretHash(secret), secretEnc, release, ct))   // two presses at once: only one gets the secret
    {
        log.LogWarning("Activate refused for {Phone} ({Ip}): already-activated (race)", pk, ip);
        return Results.Json(new { success = false, reason = "already-activated",
            message = "This phone has already been activated. Ask the Classic Leaf2Cup Team to reset the activation, then press Activate again." }, statusCode: 409);
    }
    gate.Clear(gk);
    log.LogInformation("Phone {Phone} activated -> control {Id} (release {Release}, {Side})", pk, row.CtrlId, release, side.Name);
    return Results.Json(new { success = true, deviceSecret = secret, appConfig = BuildPhoneConfig(c, row, side.Sealer) });
}
app.MapPost("/gateway/v1/activate", (HttpContext c, CancellationToken ct) => Activate(c, ct)).RequireRateLimiting("provision");
app.MapPost("/gateway/v1/activate-phone", (HttpContext c, CancellationToken ct) => Activate(c, ct)).RequireRateLimiting("provision");

// POST /gateway/v1/renew   headers: x-device-id, x-device-secret      (every ~90 days; the app does it by itself when refreshAfter is reached)
async Task<IResult> Renew(HttpContext c, CancellationToken ct)
{
    string device = c.Request.Headers["x-device-id"].ToString().Trim(), secret = c.Request.Headers["x-device-secret"].ToString().Trim();
    string ip = Ip(c);
    if (device.Length is 0 or > 60 || secret.Length is 0 or > 100)
        return Results.Json(new { success = false, message = "Send x-device-id and x-device-secret as headers." }, statusCode: 400);
    string gk = DeviceRepository.DeviceKey(device) + "|" + ip;
    if (gate.IsLocked(gk)) return Results.Json(new { success = false, reason = "locked", message = "Too many wrong attempts. Try again in 15 minutes." }, statusCode: 429);

    var (side, pr, matched) = await GatewaySides.BySecret(sides, x => x.Repo.FindByPhone(device, ct), DeviceRepository.SecretHash(secret));
    if (pr == null || !matched)
    {
        gate.Fail(gk);
        log.LogWarning("Renew refused for {Phone} ({Ip}): {Why}", DeviceRepository.DeviceKey(device), ip, pr?.SecretHash == null ? "not activated" : "wrong secret");
        // 401 device-unknown: the app deletes its file and shows the activation screen
        return Results.Json(new { success = false, reason = "device-unknown", message = "This phone is not activated. Press Activate again." }, statusCode: 401);
    }
    if (!pr.Active || !pr.IsCurrent(DateTime.Today))
    {
        log.LogWarning("Renew refused for {Phone} ({Ip}): {Why}", DeviceRepository.DeviceKey(device), ip, pr.Active ? "outside validity" : "blocked");
        return Results.Json(new { success = false, reason = "blocked", message = "The mobile access of this phone has been stopped. Contact the Classic Leaf2Cup Team." }, statusCode: 401);
    }
    gate.Clear(gk);
    await side.Repo.TouchRenewed(pr.CtrlId, ct);
    log.LogInformation("Phone {Phone} renewed (control {Id}, {Side})", DeviceRepository.DeviceKey(device), pr.CtrlId, side.Name);
    return Results.Json(new { success = true, appConfig = BuildPhoneConfig(c, pr, side.Sealer) });
}
app.MapPost("/gateway/v1/renew", (HttpContext c, CancellationToken ct) => Renew(c, ct)).RequireRateLimiting("provision");

// (removed 09-Dec-2026, older app only: /reset, /admin/activation-code, /admin/device-status, /admin/devices and the version 4 appConfig.
//  Classic Staff Master activates, blocks, re-enables and re-issues phones.)

// appConfig version 5: a phone activated per phone (sql\14_phone_activation.sql). No passwords or keys of the phone's user in it: the user logs
// in at API 2 (endpoints.login) with User ID + password; the sign-in token carries the phone (PhoneId), so API 2 knows which phone it is.
object BuildPhoneConfig(HttpContext c, ControlRow row, ConfigSealer sealer)
{
    var now = DateTimeOffset.UtcNow;
    var expires = now.AddHours(maxTokenHours);
    if (row.Validity != null && new DateTimeOffset(row.Validity.Value.Date.AddDays(1)) < expires) expires = new DateTimeOffset(row.Validity.Value.Date.AddDays(1));
    if (row.TokenMinutes > 0 && now.AddMinutes(row.TokenMinutes) < expires) expires = now.AddMinutes(row.TokenMinutes);
    // renew at API 1 every RenewDays, or before the phone's validity ends
    var refreshAfter = now.AddDays(renewDays);
    if (row.Validity != null && new DateTimeOffset(row.Validity.Value.Date) < refreshAfter) refreshAfter = new DateTimeOffset(row.Validity.Value.Date);
    if (refreshAfter < now) refreshAfter = now;

    var token = sealer.Seal(new ClientConfig
    {
        CtrlId = row.CtrlId, User = null, Company = row.ClientName, Mode = row.Mode.ToString(), Loca = row.Loca, Unit = row.Unit, MainUnit = row.MainUnit,
        DocYear = row.EffectiveDocYear, Schema = row.SchemaName, ValidFrom = row.ActiveDate, ValidTo = row.Validity, PhoneId = row.PhoneKey,
        Iat = now.ToUnixTimeSeconds(), Exp = expires.ToUnixTimeSeconds()
    });
    return new
    {
        version = 5, issuedAt = now, phoneId = row.PhoneKey,
        controlId = row.CtrlId, clientName = row.ClientName, mode = row.Mode.ToString(), loca = row.Loca, unit = row.Unit, docYear = row.EffectiveDocYear,
        api1 = new { baseUrl = $"{c.Request.Scheme}://{c.Request.Host}", activate = "/gateway/v1/activate", renew = "/gateway/v1/renew" },
        api2 = new
        {
            baseUrl = $"{scheme}://{row.IpAddress}:{row.HostedPort}",
            apiKey = row.Api2Key,
            endpoints = new
            {
                login = "/mobile/v1/auth/login",
                refresh = "/mobile/v1/auth/refresh",
                plan = "/mobile/v1/plan",
                masters = "/mobile/v1/masters/{key}",
                updateMaster = "/mobile/v1/masters/{key}/{id}",
                upload = "/mobile/v1/upload/{key}",
                faceRecognition = "/mobile/v1/face-recognition",
                faceConsent = "/mobile/v1/face-consent",
                importEye = "/mobile/v1/import-eye",
                health = "/health"
            }
        },
        auth = new { header = "Authorization", scheme = "Bearer", token },
        validFrom = row.ActiveDate, validTo = row.Validity, refreshAfter, tokenExpires = expires
    };
}

app.Run();

// one database this API 1 serves: its connection, the key that seals its tokens and the app keys that lead to it
record Side(string Name, ControlRepository Repo, ConfigSealer Sealer, Dictionary<string, string> Keys);
