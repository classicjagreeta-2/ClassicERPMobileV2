# Read-only check of the other API calls of one activated phone: API 1 renew, API 2 health / login / refresh / plan / face-recognition list / face-consent list.
# It only signs in and GETs. It never calls /activate and never writes (no upload, enroll, consent or import-eye POST, no master PUT).
# The phone's secret and the password are typed in, hidden, and are not stored or shown.
param([string]$Api1 = 'http://103.234.116.64:93', [string]$PhoneId, [string]$UserId, [string]$Secret, [string]$Password)
$ErrorActionPreference = 'Stop'
function Read-Hidden($label) {
    $p = [Runtime.InteropServices.Marshal]::SecureStringToBSTR((Read-Host $label -AsSecureString))
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($p) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p) }
}
function Get-Why($e) {
    $text = $e.ErrorDetails.Message
    if (-not $text -and $e.Exception.Response) { try { $text = (New-Object IO.StreamReader($e.Exception.Response.GetResponseStream())).ReadToEnd() } catch { } }
    try { $j = $text | ConvertFrom-Json; if ($j.reason) { "$($j.reason): $($j.message)" } else { $j.message } } catch { $e.Exception.Message }
}
if (-not $PhoneId)  { $PhoneId = Read-Host 'Phone ID' }
if (-not $Secret)   { $Secret = Read-Hidden 'Phone secret key (hidden)' }
if (-not $UserId)   { $UserId = Read-Host 'ERP user' }
if (-not $Password) { $Password = Read-Hidden 'Password (hidden)' }

$out = New-Object Collections.Generic.List[object]
function Add-Result($name, $status, $detail) { $out.Add([pscustomobject]@{ Call = $name; Status = $status; Detail = $detail }) }
function Try-Call($name, [scriptblock]$call, [scriptblock]$detail) {
    try { $r = & $call; Add-Result $name 'OK' (& $detail $r); return $r }
    catch { Add-Result $name 'FAILED' (Get-Why $_); return $null }
}

$renew = Try-Call 'API 1  POST /gateway/v1/renew' {
    Invoke-RestMethod "$Api1/gateway/v1/renew" -Method Post -Headers @{ 'x-device-id' = $PhoneId; 'x-device-secret' = $Secret }
} { param($r) "control $($r.appConfig.controlId)  $($r.appConfig.clientName)  mode $($r.appConfig.mode)" }
if (-not $renew) { $out | Format-Table -AutoSize -Wrap; return }
$cfg = $renew.appConfig; $api2 = $cfg.api2.baseUrl
$keyHeader = @{ 'x-api-key' = $cfg.api2.apiKey; 'x-device-id' = $PhoneId }

Try-Call 'API 2  GET /health' { Invoke-RestMethod "$api2/health" } { param($r) "$($r.service) $($r.status)" } | Out-Null

$body = [Text.Encoding]::UTF8.GetBytes((@{ userId = $UserId; password = $Password } | ConvertTo-Json))
$login = Try-Call 'API 2  POST /mobile/v1/auth/login' {
    Invoke-RestMethod "$api2/mobile/v1/auth/login" -Method Post -ContentType 'application/json' -Body $body -Headers ($keyHeader + @{ 'x-signin-token' = $cfg.auth.token })
} { param($r) "user $($r.appUser)  units $(@($r.units).Count)  token expires $($r.tokenExpires)" }
if (-not $login) { $out | Format-Table -AutoSize -Wrap; return }
$h = @{ Authorization = "Bearer $($login.token)"; 'x-device-id' = $PhoneId }

Try-Call 'API 2  POST /mobile/v1/auth/refresh' {
    Invoke-RestMethod "$api2/mobile/v1/auth/refresh" -Method Post -Headers ($keyHeader + @{ Authorization = "Bearer $($login.token)" })
} { param($r) "new token expires $($r.tokenExpires)" } | Out-Null

Try-Call 'API 2  GET /mobile/v1/plan' { Invoke-RestMethod "$api2/mobile/v1/plan" -Headers $h } {
    param($r) $e = @($r); foreach ($p in $r.PSObject.Properties) { if ($p.Value -is [array]) { $e = $p.Value } }; "$(@($e).Count) plan entries"
} | Out-Null

Try-Call 'API 2  GET /mobile/v1/face-recognition' { Invoke-RestMethod "$api2/mobile/v1/face-recognition?limit=5" -Headers $h } {
    param($r) "success=$($r.success)  rows returned $(@($r.rows).Count)"
} | Out-Null

Try-Call 'API 2  GET /mobile/v1/face-consent' { Invoke-RestMethod "$api2/mobile/v1/face-consent?limit=5" -Headers $h } {
    param($r) "success=$($r.success)  rows returned $(@($r.rows).Count)"
} | Out-Null

$out | Format-Table -AutoSize -Wrap
Write-Host 'Not tested (they change data): POST /upload/{key}, PUT /masters/{key}/{id}, POST /face-recognition, POST /face-consent, POST /import-eye. Test those on a test phone.'
