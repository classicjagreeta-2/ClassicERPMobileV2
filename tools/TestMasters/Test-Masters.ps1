# Reads every master of one activated phone from API 2 and shows the number of rows, per LOCA and how many codes repeat.
# READ ONLY: it signs in (API 1 /renew, API 2 /auth/login) and only GETs. It never calls /activate and saves nothing.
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
    try { ($text | ConvertFrom-Json).message } catch { $e.Exception.Message }
}
if (-not $PhoneId)  { $PhoneId = Read-Host 'Phone ID' }
if (-not $Secret)   { $Secret = Read-Hidden 'Phone secret key (hidden)' }
if (-not $UserId)   { $UserId = Read-Host 'ERP user' }
if (-not $Password) { $Password = Read-Hidden 'Password (hidden)' }

try { $cfg = (Invoke-RestMethod "$Api1/gateway/v1/renew" -Method Post -Headers @{ 'x-device-id' = $PhoneId; 'x-device-secret' = $Secret }).appConfig }
catch { Write-Host "API 1 sign-in failed: $(Get-Why $_)" -ForegroundColor Red; return }
Write-Host "Phone $($cfg.phoneId)  control $($cfg.controlId)  $($cfg.clientName)  mode $($cfg.mode)  LOCA $($cfg.loca)"
$api2 = $cfg.api2.baseUrl
$body = [Text.Encoding]::UTF8.GetBytes((@{ userId = $UserId; password = $Password } | ConvertTo-Json))
try { $login = Invoke-RestMethod "$api2/mobile/v1/auth/login" -Method Post -ContentType 'application/json' -Body $body -Headers @{ 'x-api-key' = $cfg.api2.apiKey; 'x-signin-token' = $cfg.auth.token; 'x-device-id' = $PhoneId } }
catch { Write-Host "API 2 login failed: $(Get-Why $_)" -ForegroundColor Red; return }
$h = @{ Authorization = "Bearer $($login.token)" }
try { $plan = Invoke-RestMethod "$api2/mobile/v1/plan" -Headers $h } catch { Write-Host "Plan failed: $(Get-Why $_)" -ForegroundColor Red; return }
$entries = @($plan); foreach ($p in $plan.PSObject.Properties) { if ($p.Value -is [array]) { $entries = $p.Value } }

$result = foreach ($m in $entries | Where-Object { $_.type -eq 'READ' -and $_.path -like '/mobile/v1/masters/*' }) {
    $rows = New-Object Collections.Generic.List[object]
    try {
        do {
            $r = Invoke-RestMethod "$api2$($m.path)?offset=$($rows.Count)&limit=2000" -Headers $h
            foreach ($x in $r.rows) { $rows.Add($x) }
        } while ($r.hasMore -and @($r.rows).Count -gt 0)
        $status = if ($rows.Count -eq 0) { 'EMPTY' } elseif ($rows.Count -ne $r.total) { "got $($rows.Count) of $($r.total)" } else { 'OK' }
    } catch { $status = 'FAILED: ' + (Get-Why $_) }
    $names = if ($rows.Count) { $rows[0].PSObject.Properties.Name } else { @() }
    $codeCol = @('CODE', 'EMPCD', 'KMCD', 'ELPCODE' | Where-Object { $names -contains $_ })[0]
    if ($m.key -eq 'leaf-type' -and $names -contains 'ELPCODE') { $codeCol = 'ELPCODE' }
    $loca = if ($names -contains 'LOCA') { ($rows | Group-Object LOCA | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ' ' } else { '-' }
    [pscustomobject]@{
        Master = $m.key; Rows = $rows.Count
        Codes = if ($codeCol) { @($rows | Group-Object $codeCol).Count } else { '-' }
        'Code+Type' = if ($codeCol -and $names -contains 'PTYPE') { @($rows | Group-Object $codeCol, PTYPE).Count } else { '-' }
        Status = $status; 'Rows per LOCA' = $loca
    }
}
$result | Format-Table -AutoSize -Wrap
Write-Host 'Rows = sent by API 2.  Codes = shown if the app lists each code once.  Code+Type = shown if it uses CODE + PTYPE.'
Write-Host 'For Dewan, division must be: Rows 42, Codes 28, Code+Type 42, DEWAN=21 LABAC=11 BURTOLL=10.'
