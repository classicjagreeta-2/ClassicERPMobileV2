using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mobile.Common;
using Mobile.DataApi;
using Oracle.ManagedDataAccess.Client;

// API 2 - runs on each client server (the IP:Hosted_port the phone was given). It has NO central database.
// 1. POST /mobile/v1/auth/token  headers x-api-key (this server's API 2 key, given to the app as appConfig.api2.apiKey) and
//    x-signin-token (appConfig.auth.token from API 1). Both must be right; API 2 then issues ITS OWN access token ("a2.").
// 2. Every other call carries that API 2 token (Authorization: Bearer <a2 token>): it says which company / mode / LOCA-UNIT / schema the
//    phone serves, but holds no database connection. API 2 connects to the client's database with the login in ITS OWN settings below,
//    reads the master setup table (MOBILE_MASTER_CONFIG) and fetches the data it describes.
// Settings (environment variables preferred):
//   DataApi__ConfigKey      the SAME key as Gateway__ConfigKey (>= 32 characters)
//   DataApi__ApiKey         this server's API 2 key (16+ characters); the same value goes into MOBILE_CONTROL.API2_KEY of its companies
//   DataApi__TokenHours     how long one API 2 token / refresh lasts (default 24)
//   DataApi__SignInMaxDays  how often the phone must sign in to API 1 again; API 2 refreshes on its own until then (default 30)
//   DataApi__DbService      Oracle service name of the client database (required)
//   DataApi__DbUser         database user (required);  DataApi__DbPassword  its password (required)
//   DataApi__DbHost         Oracle host as seen from THIS server (default localhost);  DataApi__DbPort  (default 1521)
//   DataApi__EnableSwagger  true | false
var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService();   // runs as a Windows service when started by the service manager; an ordinary console program otherwise
var cfg = builder.Configuration.GetSection("DataApi");
var signIn = new ConfigSealer(cfg["ConfigKey"] ?? "", ConfigSealer.SignIn);        // opens API 1's sign-in token (token call only)
var sealer = new ConfigSealer(cfg["ConfigKey"] ?? "", ConfigSealer.Api2Access);    // API 2's own access tokens (every other call)
var api2Key = (cfg["ApiKey"] ?? "").Trim();
// API 2's own token: each refresh gives tokenHours more, but the phone must sign in to API 1 again every signInMaxDays
var tokenHours = double.TryParse(cfg["TokenHours"], System.Globalization.CultureInfo.InvariantCulture, out var th) && th is >= 1 and <= 24 * 7 ? th : 24;
var signInMaxDays = int.TryParse(cfg["SignInMaxDays"], out var sd) && sd is >= 1 and <= 365 ? sd : 30;
if (api2Key.Length is > 0 and < 16) throw new InvalidOperationException("DataApi:ApiKey must be at least 16 characters.");
string Need(string k) => string.IsNullOrWhiteSpace(cfg[k]) ? throw new InvalidOperationException($"DataApi:{k} is not set.") : cfg[k]!.Trim();
var dbHost = string.IsNullOrWhiteSpace(cfg["DbHost"]) ? "localhost" : cfg["DbHost"]!.Trim();
var dbService = Need("DbService");
foreach (var (v, w) in new[] { (dbService, "DbService"), (dbHost, "DbHost") })
    if (v.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-'))) throw new InvalidOperationException($"DataApi:{w} has illegal characters.");
var dbPort = int.TryParse(cfg["DbPort"], out var p0) && p0 is > 0 and < 65536 ? p0 : 1521;
var connString = new OracleConnectionStringBuilder
{ UserID = Need("DbUser"), Password = Need("DbPassword"), DataSource = $"//{dbHost}:{dbPort}/{dbService}", ConnectionTimeout = 20 }.ConnectionString;
builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Limits.MaxRequestBodySize = 8 * 1024 * 1024; });
// Swagger UI at /swagger; off unless DataApi__EnableSwagger=true (keep it off on a public server). "Authorize" takes the config from API 1.
var swagger = string.Equals(cfg["EnableSwagger"], "true", StringComparison.OrdinalIgnoreCase);
if (swagger)
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(o =>
    {
        o.OperationFilter<AppUserHeader>();
        o.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
        { Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http, Scheme = "bearer", Description = "API 2's access token: the \"token\" returned by POST /mobile/v1/auth/token" });
        o.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
        {{ new Microsoft.OpenApi.Models.OpenApiSecurityScheme { Reference = new Microsoft.OpenApi.Models.OpenApiReference { Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme, Id = "Bearer" } }, Array.Empty<string>() }});
    });
}
// Compressed replies (gzip / brotli) when the phone asks for them (Accept-Encoding; Android's HTTP clients do by themselves).
// Masters are large repetitive JSON: the BSP / DEWN employee list is 15.5 MB plain and about 1 MB gzipped.
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
});
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
var app = builder.Build();
app.UseResponseCompression();
if (swagger) { app.UseSwagger(); app.UseSwaggerUI(); }
var log = app.Logger;

// every company served here uses this server's own database login (DataApi__Db* settings); the token only picks the schema / unit
OracleConnection Open(ControlRow _) => new(connString);

// a company's settings (from its sealed config) and its master list (read from ITS database) are cached for a minute
var cache = new ConcurrentDictionary<string, (DateTime At, ControlRow Row, List<MasterItem> Items)>();
async Task<(ControlRow Row, List<MasterItem> Items)> Load(ClientConfig config, string blob, CancellationToken ct)
{
    var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(blob)));
    if (cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromSeconds(60)) return (hit.Row, hit.Items);
    var row = config.ToControlRow();
    var table = row.ConfigTable!;
    var items = await new ControlRepository(connString, table)
        .LoadItems(row, onBad: b => log.LogError("{Table} row skipped for control {Id}: {Why}", table, config.CtrlId, b), ct: ct);
    if (cache.Count > 500) foreach (var old in cache.Where(k => DateTime.UtcNow - k.Value.At > TimeSpan.FromMinutes(5)).Select(k => k.Key).ToList()) cache.TryRemove(old, out _);
    cache[key] = (DateTime.UtcNow, row, items);
    return (row, items);
}

// which of LOCA / UNIT / DOC_YEAR a table has (VB filters only by the columns that exist); read once per table, kept while API 2 runs
var scopeCols = new ConcurrentDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
ISet<string> ScopeColumns(MasterItem m, ControlRow row) => scopeCols.GetOrAdd(MasterQuery.Schema(m, row) + "." + m.Table, _ =>
{
    using var con = new OracleConnection(connString); con.Open();
    using var c = con.CreateCommand(); c.BindByName = true;
    c.CommandText = "SELECT COLUMN_NAME FROM ALL_TAB_COLUMNS WHERE OWNER = UPPER(:o) AND TABLE_NAME = UPPER(:t) AND COLUMN_NAME IN ('LOCA','UNIT','DOC_YEAR')";
    c.Parameters.Add("o", OracleDbType.Varchar2).Value = MasterQuery.Schema(m, row);
    c.Parameters.Add("t", OracleDbType.Varchar2).Value = m.Table;
    var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    using var r = c.ExecuteReader(); while (r.Read()) set.Add(r.GetString(0));
    return set;
});

static void Bind(OracleCommand cmd, Dictionary<string, object?> binds)
{
    foreach (var (k, v) in binds) cmd.Parameters.Add(k, OracleDbType.Varchar2).Value = v ?? DBNull.Value;
}

var v1 = app.MapGroup("/mobile/v1");
// every call needs the sealed config API 1 issued: it must open with our key and not be expired
v1.AddEndpointFilter(async (ctx, next) =>
{
    var http = ctx.HttpContext;
    var auth = http.Request.Headers.Authorization.ToString();
    var blob = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : null;
    var (config, problem) = sealer.Open(blob);
    if (config == null)
        // reason: "token-expired" = get a new token from API 1 silently and retry; "token-invalid" = sign in to API 1 again
        return Results.Json(new { success = false, reason = problem == "expired" ? "token-expired" : "token-invalid", message = problem == "expired"
            ? "The API 2 token has expired. Renew it with POST /mobile/v1/auth/refresh (no API 1 needed)."
            : "Send API 2's token (from POST /mobile/v1/auth/token) as Authorization: Bearer <token>." }, statusCode: 401);
    ControlRow row; List<MasterItem> items;
    try { (row, items) = await Load(config, blob!, http.RequestAborted); }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        log.LogError(ex, "Could not read the master setup of control {Id} from its database", config.CtrlId);
        return Results.Json(new { success = false, message = "This company's database could not be reached, or its MOBILE_MASTER_CONFIG table is missing." }, statusCode: 503);
    }
    http.Items["row"] = row; http.Items["items"] = items; http.Items["tokenUser"] = config.AppUser;
    http.Items["ctx"] = new Ctx(row, items, m => ScopeColumns(m, row));
    return await next(ctx);
});

app.MapGet("/health", () => Results.Json(new { status = "ok", service = "Mobile.DataApi" }));

// POST /mobile/v1/auth/token   headers: x-api-key (API 2 key = appConfig.api2.apiKey), x-signin-token (appConfig.auth.token from API 1),
//                              x-device-id (this phone)
// Returns API 2's own access token for the same company, valid until the sign-in token expires. Outside the v1 group: it is the one
// call that does not need an API 2 token yet.
// Machine check: when the company has an active 'machine' item (OP_TYPE CONTROL, e.g. table M_MACHINE, COLUMN_LIST = device column,
// machine code column, name column), the phone must be in that table for the company's LOCA (+ UNIT in MVC). The office registers
// phones there; an unknown phone gets 403 device-not-registered with its id, so it can be given to the office.
// header x-api-key must be this server's API 2 key; null = fine, otherwise the reply to send
IResult? KeyRefused(HttpContext c, string call)
{
    if (api2Key == "") return Results.Json(new { success = false, message = "The API 2 key is not set on this server (DataApi__ApiKey)." }, statusCode: 503);
    var given = Encoding.UTF8.GetBytes(c.Request.Headers["x-api-key"].ToString().Trim()); var mine = Encoding.UTF8.GetBytes(api2Key);
    if (given.Length == mine.Length && CryptographicOperations.FixedTimeEquals(given, mine)) return null;
    log.LogWarning("API 2 {Call} refused: wrong API 2 key from {Ip}", call, c.Connection.RemoteIpAddress);
    return Results.Json(new { success = false, reason = "api-key-invalid", message = "The API 2 key is wrong. Use appConfig.api2.apiKey." }, statusCode: 401);
}

// the phone (header x-device-id) must be in the customer's machine master when the company has the 'machine' item.
// Returns (reply to send, null) when refused, or (null, machine) when fine (machine = null if the company has no machine check).
async Task<(IResult? Refused, object? Machine)> MachineCheck(HttpContext c, ClientConfig config, string blob)
{
    var device = c.Request.Headers["x-device-id"].ToString().Trim();
    try
    {
        var (row, items) = await Load(config, blob, c.RequestAborted);
        var mi = items.FirstOrDefault(i => i.ItemKey.Equals("machine", StringComparison.OrdinalIgnoreCase) && i.Op == OpType.Control);
        if (mi == null) return (null, null);
        if (device.Length is 0 or > 60) return (Results.Json(new { success = false, message = "Send this phone's device id in header x-device-id." }, statusCode: 400), null);
        MasterQuery.Validate(mi, row);
        string devCol = mi.Columns.ElementAtOrDefault(0) ?? "PHONE_ID", codeCol = mi.Columns.ElementAtOrDefault(1) ?? "CODE", nameCol = mi.Columns.ElementAtOrDefault(2) ?? codeCol;
        var ctx = new Ctx(row, items, m => ScopeColumns(m, row));
        using var con = Open(row); await con.OpenAsync(c.RequestAborted);
        using var cmd = con.CreateCommand(); cmd.BindByName = true;
        cmd.CommandText = $"SELECT TRIM({codeCol}), TRIM({nameCol}) FROM {ctx.Table(mi)} " +
                          $"WHERE UPPER(REPLACE(REPLACE(REPLACE(TRIM({devCol}), ' ', ''), '-', ''), ':', '')) = :dev{ctx.ScopeSql(mi)}";
        cmd.Parameters.Add("dev", OracleDbType.Varchar2).Value = new string(device.Where(ch => ch is not (' ' or '-' or ':')).ToArray()).ToUpperInvariant();
        ctx.BindScope(cmd, mi);
        using var rd = await cmd.ExecuteReaderAsync(c.RequestAborted);
        if (!await rd.ReadAsync(c.RequestAborted))
        {
            log.LogWarning("API 2 token refused for control {Id}: device {Device} not in {Table}", config.CtrlId, device, mi.Table);
            var where = row.Mode == AppMode.MVC ? $"{row.Loca} / {row.Unit}" : row.Loca;
            return (Results.Json(new { success = false, reason = "device-not-registered", deviceId = device,
                message = $"This phone is not registered for {where}. Give its device id ({device}) to the office to enter in the machine master." }, statusCode: 403), null);
        }
        return (null, new { code = rd.IsDBNull(0) ? null : rd.GetString(0), name = rd.IsDBNull(1) ? null : rd.GetString(1) });
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        log.LogError(ex, "Machine check failed for control {Id}", config.CtrlId);
        return (Results.Json(new { success = false, message = "The phone could not be checked against the machine master." }, statusCode: 503), null);
    }
}

// the customer-end user check for the token and refresh calls: header x-app-user (or the user already sealed in the token) must be in the
// company's user-login table and have a row in its user-schema-link. (null, null) = the company has no such items: go ahead as before.
async Task<(IResult? Refused, string? User)> UserCheck(HttpContext c, ClientConfig config, string blob, string? tokenUser)
{
    var (bad, user) = UserGateApi.Pick(c, tokenUser);
    if (bad != null) return (bad, null);
    try
    {
        var (row, items) = await Load(config, blob, c.RequestAborted);
        return await UserGateApi.Check(user, new Ctx(row, items, m => ScopeColumns(m, row)), Open, log, c.RequestAborted);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        log.LogError(ex, "User check could not start for control {Id}", config.CtrlId);
        return (Results.Json(new { success = false, reason = "user-check-failed", message = "The user could not be checked at the customer's database." }, statusCode: 503), null);
    }
}

app.MapPost("/mobile/v1/auth/token", async (HttpContext c) =>
{
    if (KeyRefused(c, "token") is { } k) return k;
    var blob = c.Request.Headers["x-signin-token"].ToString().Trim();
    var (config, problem) = signIn.Open(blob);
    if (config == null)
        return Results.Json(new { success = false, reason = problem == "expired" ? "token-expired" : "token-invalid", message = problem == "expired"
            ? "The sign-in token has expired. Sign in to API 1 again." : "Send appConfig.auth.token from API 1 in header x-signin-token." }, statusCode: 401);
    var (refused, machine) = await MachineCheck(c, config, blob);
    if (refused != null) return refused;
    // customer-end user check: valid in user-login, has access in user-schema-link (only for a company with those items active)
    var (uRefused, appUser) = await UserCheck(c, config, blob, null);
    if (uRefused != null) return uRefused;
    config.AppUser = appUser;          // sealed into API 2's token: the later calls know the user was checked
    var token = sealer.Seal(config);   // same company details and expiry as the sign-in token; Iat = the API 1 sign-in time
    log.LogInformation("API 2 token issued for control {Id}", config.CtrlId);
    return Results.Json(new { success = true, token, tokenExpires = DateTimeOffset.FromUnixTimeSeconds(config.Exp),
        signInRequiredBy = Api2Tokens.SignInRequiredBy(config, signInMaxDays), machine, appUser });
}).WithSummary("Get API 2's access token with the API 2 key and API 1's sign-in token");

// POST /mobile/v1/auth/refresh   headers: x-api-key, x-device-id, Authorization: Bearer <API 2 token, may already be expired>
// Gives a new API 2 token for another DataApi__TokenHours (24) WITHOUT API 1, as long as: the key is right, the token is genuine,
// the phone is still in the machine master, the company's validity date has not passed, and the phone signed in to API 1 within the
// last DataApi__SignInMaxDays (30). Otherwise 401 signin-required / company-expired: the app signs in to API 1 again.
app.MapPost("/mobile/v1/auth/refresh", async (HttpContext c) =>
{
    if (KeyRefused(c, "refresh") is { } k) return k;
    var auth = c.Request.Headers.Authorization.ToString();
    var blob = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : "";
    var (config, _) = sealer.Open(blob, allowExpired: true);
    if (config == null)
        return Results.Json(new { success = false, reason = "token-invalid", message = "Send the current API 2 token as Authorization: Bearer <token>." }, statusCode: 401);
    var now = DateTimeOffset.UtcNow;
    if (Api2Tokens.RefreshRefused(config, now, signInMaxDays) is { } why)
        return Results.Json(new { success = false, reason = why, message = why == "company-expired"
            ? "The company's mobile access has ended. Sign in to API 1 again." : $"Sign in to API 1 again (required every {signInMaxDays} days)." }, statusCode: 401);
    var (refused, machine) = await MachineCheck(c, config, blob);
    if (refused != null) return refused;
    // the user is checked again: one removed from USER_JAG or from USER_SCHEMA_LINK since the last token is cut off here
    var (uRefused, appUser) = await UserCheck(c, config, blob, config.AppUser);
    if (uRefused != null) return uRefused;
    var next = new ClientConfig
    {
        CtrlId = config.CtrlId, User = config.User, AppUser = appUser, Company = config.Company, Mode = config.Mode, Loca = config.Loca, Unit = config.Unit, MainUnit = config.MainUnit,
        DocYear = config.DocYear, Schema = config.Schema, ValidFrom = config.ValidFrom, ValidTo = config.ValidTo,
        Iat = config.Iat,   // unchanged: the 30-day count runs from the last API 1 sign-in
        Exp = Api2Tokens.NextExpiry(config, now, tokenHours, signInMaxDays).ToUnixTimeSeconds()
    };
    log.LogInformation("API 2 token refreshed for control {Id}", config.CtrlId);
    return Results.Json(new { success = true, token = sealer.Seal(next), tokenExpires = DateTimeOffset.FromUnixTimeSeconds(next.Exp),
        signInRequiredBy = Api2Tokens.SignInRequiredBy(next, signInMaxDays), machine, appUser });
}).WithSummary("Renew API 2's token without API 1 (phone still registered, signed in to API 1 within 30 days)");

static (ControlRow Row, List<MasterItem> Items) Cx(HttpContext c) => ((ControlRow)c.Items["row"]!, (List<MasterItem>)c.Items["items"]!);

// GET /mobile/v1/plan - the masters this company's database says the phone should read, in order, with the call for each
v1.MapGet("/plan", (HttpContext c) =>
{
    var (row, items) = Cx(c);
    return Results.Json(new { success = true, clientName = row.ClientName, mode = row.Mode.ToString(), validTo = row.Validity, syncPlan = PlanBuilder.Build(items) });
});

// GET /mobile/v1/masters/{key}                       the whole master (as before)
// GET /mobile/v1/masters/{key}?offset=0&limit=5000   one page: rows offset+1 .. offset+limit, plus total and hasMore.
//     Big masters (employee: 100 000+ rows, 15 MB) should be read in pages: fetch with offset 0, limit N, then offset N, 2N ... until hasMore is false.
v1.MapGet("/masters/{key}", async (HttpContext c, string key, int? offset, int? limit, CancellationToken ct) =>
{
    var (row, items) = Cx(c);
    var item = items.FirstOrDefault(i => i.ItemKey.Equals(key, StringComparison.OrdinalIgnoreCase) && i.Op == OpType.Read);
    if (item == null) return Results.Json(new { success = false, message = "Unknown master." }, statusCode: 404);
    var paged = limit != null || offset != null;
    if (paged && (limit is null or < 1 or > MasterQuery.MaxPageSize || offset is < 0))
        return Results.Json(new { success = false, message = $"For a page send limit 1 to {MasterQuery.MaxPageSize} and offset 0 or more." }, statusCode: 400);
    try
    {
        using var con = Open(row);
        await con.OpenAsync(ct);
        if (MasterQuery.NeedsListingCheck(item, row))   // VB app with a MAIN_UNIT: only tables listed in MASTER_TABLE_LOCATION; no MAIN_UNIT = read the schema directly
        {
            var chk = MasterQuery.BuildListingCheck(item, row);
            using var lc = con.CreateCommand(); lc.BindByName = true; lc.CommandText = chk.Sql; Bind(lc, chk.Binds);
            if (Convert.ToInt32(await lc.ExecuteScalarAsync(ct)) == 0) return Results.Json(new { success = false, message = "Master not available for this unit." }, statusCode: 404);
        }
        var q = MasterQuery.BuildSelect(item, row, ((Ctx)c.Items["ctx"]!).Columns(item));
        long total = 0;
        if (paged)
        {
            var cq = MasterQuery.BuildCount(q);
            using var cc = con.CreateCommand(); cc.BindByName = true; cc.CommandText = cq.Sql; Bind(cc, cq.Binds);
            total = Convert.ToInt64(await cc.ExecuteScalarAsync(ct));
            q = MasterQuery.BuildPage(q, offset ?? 0, limit!.Value);
        }
        using var cmd = con.CreateCommand(); cmd.BindByName = true; cmd.CommandText = q.Sql; Bind(cmd, q.Binds);
        using var rd = await cmd.ExecuteReaderAsync(ct);
        rd.FetchSize = 4 * 1024 * 1024;   // fewer round trips to Oracle for big masters (default 128 KB)
        var rows = new List<Dictionary<string, object?>>();
        while (await rd.ReadAsync(ct))
        {
            var o = new Dictionary<string, object?>(rd.FieldCount);
            for (var i = 0; i < rd.FieldCount; i++)
            {
                var name = rd.GetName(i);
                if (paged && name == MasterQuery.PageRowColumn) continue;   // the paging row number is not part of the master
                var v = rd.IsDBNull(i) ? null : rd.GetValue(i);
                o[name] = v is byte[] b ? Convert.ToBase64String(b) : v is string s ? s.Trim() : v;
            }
            rows.Add(o);
        }
        if (!paged)
        {
            log.LogInformation("Master {Key} for control {Id}: {N} rows", key, row.CtrlId, rows.Count);
            return Results.Json(new { success = true, key = item.ItemKey, count = rows.Count, rows });
        }
        var from = offset ?? 0;
        log.LogInformation("Master {Key} for control {Id}: rows {From}-{To} of {Total}", key, row.CtrlId, from + 1, from + rows.Count, total);
        return Results.Json(new { success = true, key = item.ItemKey, count = rows.Count, offset = from, limit, total, hasMore = from + rows.Count < total, rows });
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        log.LogError(ex, "Master {Key} failed for control {Id}", key, row.CtrlId);
        // say why, so a setup mistake (wrong table / column, missing grant, LOCA / UNIT missing) can be found without the server log;
        // only the Oracle error number or the setup check's own text, never SQL or connection details
        var why = ex switch
        {
            OracleException oe => $"ORA-{oe.Number:00000}" + oe.Number switch
            {
                942 => " (table not found, or no SELECT grant)",
                904 => " (a column in the setup does not exist in the table)",
                _ => ""
            },
            InvalidOperationException ie => ie.Message,
            _ => null
        };
        return Results.Json(new { success = false, message = "The master could not be read." + (why == null ? "" : " " + why), error = why }, statusCode: 500);
    }
});

// PUT /mobile/v1/masters/{key}/{id}   body { "value": "..." }  sets the ONE column configured as UPDATE_COL (employee face id)
v1.MapPut("/masters/{key}/{id}", async (HttpContext c, string key, string id, JsonObject body, CancellationToken ct) =>
{
    var (row, items) = Cx(c);
    var item = items.FirstOrDefault(i => i.ItemKey.Equals(key, StringComparison.OrdinalIgnoreCase));
    if (item?.UpdateColumn == null || item.UpdateKeyColumn == null) return Results.Json(new { success = false, message = "This master cannot be updated." }, statusCode: 404);
    var value = body["value"]?.GetValue<string>();
    if (value != null && value.Length > item.UpdateMaxLength) return Results.Json(new { success = false, message = "Value too long." }, statusCode: 400);
    using var con = Open(row); await con.OpenAsync(ct);
    using var cmd = con.CreateCommand(); cmd.BindByName = true;
    var ctxU = (Ctx)c.Items["ctx"]!;
    cmd.CommandText = $"UPDATE {MasterQuery.Schema(item, row)}.{item.Table} SET {item.UpdateColumn} = :val WHERE {item.UpdateKeyColumn} = :id" + ctxU.ScopeSql(item);
    cmd.Parameters.Add("val", OracleDbType.Varchar2).Value = string.IsNullOrEmpty(value) ? DBNull.Value : value;
    cmd.Parameters.Add("id", OracleDbType.Varchar2).Value = id;
    ctxU.BindScope(cmd, item);
    var n =await cmd.ExecuteNonQueryAsync(ct);
    return n == 1 ? Results.Json(new { success = true }) : Results.Json(new { success = false, message = "No such record." }, statusCode: 404);
});

// POST /mobile/v1/upload/{key}   body: JSON array of rows (or { "rows": [...] }). Only the columns in COLUMN_LIST are accepted;
// MVC rows get LOCA/UNIT from the control row (never from the phone). A row that already exists (ORA-00001) is counted as skipped.
v1.MapPost("/upload/{key}", async (HttpContext c, string key, JsonNode body, CancellationToken ct) =>
{
    var (row, items) = Cx(c);
    // face-consent, face-recognition and import-eye have their own calls with business rules; they never go through this generic insert
    var item = items.FirstOrDefault(i => i.ItemKey.Equals(key, StringComparison.OrdinalIgnoreCase) && i.Op == OpType.UploadInsert
                                         && i.ItemKey is not ("face-consent" or "face-recognition" or "import-eye"));
    if (item == null) return Results.Json(new { success = false, message = "Unknown upload." }, statusCode: 404);
    var rows = (body as JsonArray ?? body["rows"] as JsonArray)?.OfType<JsonObject>().ToList();
    if (rows == null || rows.Count == 0 || rows.Count > 500) return Results.Json(new { success = false, message = "Send 1 to 500 rows." }, statusCode: 400);
    var allowed = new HashSet<string>(item.Columns, StringComparer.OrdinalIgnoreCase);
    int inserted = 0, skipped = 0; var errors = new List<string>();
    using var con = Open(row); await con.OpenAsync(ct);
    for (var n = 0; n < rows.Count; n++)
    {
        var cols = new List<string>(); var cmd = con.CreateCommand(); cmd.BindByName = true;
        foreach (var (name, val) in rows[n])
        {
            if (!allowed.Contains(name)) { errors.Add($"row {n + 1}: column {name} not allowed"); cols.Clear(); break; }
            cols.Add(name.ToUpperInvariant());
            var p = cmd.Parameters.Add("p" + (cols.Count - 1), OracleDbType.Varchar2);
            if (val == null) p.Value = DBNull.Value;
            else if (val.GetValueKind() is JsonValueKind.Number) { p.OracleDbType = OracleDbType.Decimal; p.Value = val.GetValue<decimal>(); }
            else
            {
                var s = val.ToString();
                if (s.Length >= 19 && s[4] == '-' && s[10] == 'T' && DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt)) { p.OracleDbType = OracleDbType.TimeStamp; p.Value = dt; }
                else p.Value = s;
            }
        }
        if (cols.Count == 0) { cmd.Dispose(); continue; }
        var vals = cols.Select((_, i) => ":p" + i).ToList();
        ((Ctx)c.Items["ctx"]!).AddScopeColumns(cmd, item, cols, vals);   // the company's LOCA / UNIT / DOC_YEAR, never the phone's
        cmd.CommandText = $"INSERT INTO {MasterQuery.Schema(item, row)}.{item.Table} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", vals)})";
        try { await cmd.ExecuteNonQueryAsync(ct); inserted++; }
        catch (OracleException ex) when (ex.Number == 1) { skipped++; }
        catch (OracleException ex) { errors.Add($"row {n + 1}: ORA-{ex.Number:00000}"); log.LogWarning("Upload {Key} row {N}: ORA-{Code}", key, n + 1, ex.Number); }
        finally { cmd.Dispose(); }
    }
    log.LogInformation("Upload {Key} for control {Id}: {I} inserted, {S} skipped, {E} errors", key, row.CtrlId, inserted, skipped, errors.Count);
    return Results.Json(new { success = errors.Count == 0, inserted, skipped, errors });
});

FaceApi.Map(v1, Open, log);
ImportEyeApi.Map(v1, Open, log);
DeviceCheckApi.Map(v1, Open, log);

app.Run();

