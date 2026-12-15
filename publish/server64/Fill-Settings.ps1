# Fills in Start-API2-DataApi.cmd (same folder) on the client's server. Run it THERE. It asks for the database password and for API 1's
# ConfigKey (both hidden), creates new ApiKey and PhoneIdKey when they are still placeholders, and never shows a value on the screen.
# Run again to change the connection or password: existing keys are kept (changing PhoneIdKey would undo every phone registration).
param([string]$DbHost, [int]$DbPort = 1521, [string]$DbService, [string]$DbUser = 'CLASSICNEW', [string]$DbPassword, [string]$ConfigKey, [switch]$NoPortTest)
$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot 'Start-API2-DataApi.cmd'
if (-not (Test-Path $file)) { throw "Not found: $file - put this script next to Start-API2-DataApi.cmd." }
function Read-Hidden($label) {
    $p = [Runtime.InteropServices.Marshal]::SecureStringToBSTR((Read-Host $label -AsSecureString))
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($p).Trim() } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($p) }
}
function New-Key { $b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); ($b | ForEach-Object { $_.ToString('x2') }) -join '' }
function Test-Port($h) { $c = New-Object Net.Sockets.TcpClient; try { $c.BeginConnect($h, $DbPort, $null, $null).AsyncWaitHandle.WaitOne(4000) -and $c.Connected } catch { $false } finally { $c.Close() } }

if (-not $DbHost)    { $DbHost = Read-Host 'Oracle server (name or IP, without the port)' }
if (-not $DbService) { $DbService = Read-Host 'Oracle service name' }
if ($DbHost -match '[^A-Za-z0-9._-]') { throw 'The Oracle server must be a name or IP only, without ":1521".' }
if (-not $DbPassword) { $DbPassword = Read-Hidden "Password of $DbUser (hidden)" }
if (-not $ConfigKey)  { $ConfigKey = Read-Hidden 'ConfigKey = Gateway__ConfigKey of API 1, port 93 (hidden)' }
if (-not $DbPassword) { throw 'No password given - nothing was changed.' }
if ($ConfigKey.Length -lt 32) { throw 'The ConfigKey must have at least 32 characters: copy Gateway__ConfigKey from API 1. Nothing was changed.' }

$lines = [IO.File]::ReadAllLines($file)
$set = [ordered]@{ DbHost = $DbHost; DbPort = "$DbPort"; DbService = $DbService; DbUser = $DbUser; DbPassword = $DbPassword; ConfigKey = $ConfigKey }
$note = @()
foreach ($k in 'ApiKey', 'PhoneIdKey') {
    $now = ($lines | Where-Object { $_.StartsWith("set DataApi__$k=") }) -replace '^[^=]*=', ''
    if ("$now".Trim() -eq '' -or "$now".StartsWith('<')) { $set[$k] = New-Key; $note += "$k : new key created" } else { $note += "$k : kept" }
}
foreach ($k in $set.Keys) {
    $at = @(0..($lines.Count - 1) | Where-Object { $lines[$_].StartsWith("set DataApi__$k=") })
    if ($at.Count -ne 1) { throw "Expected one line 'set DataApi__$k=' in $file. Nothing was changed." }
    $lines[$at[0]] = "set DataApi__$k=" + $set[$k]
}
[IO.File]::WriteAllLines($file, $lines, (New-Object Text.UTF8Encoding $false))
Write-Host "Saved: $file" -ForegroundColor Green
Write-Host "Database: $DbUser on //${DbHost}:$DbPort/$DbService"
$note | ForEach-Object { Write-Host $_ }
if (-not $NoPortTest) {
    if (Test-Port $DbHost) { Write-Host "Oracle port: ${DbHost}:$DbPort answers" -ForegroundColor Green }
    else { Write-Host "Oracle port: ${DbHost}:$DbPort does NOT answer from this server. If Oracle runs on this same server, run this script again with -DbHost localhost" -ForegroundColor Yellow }
}
Write-Host 'Next: powershell -ExecutionPolicy Bypass -File C:\ClassicMobileV2\Install-IIS.ps1 -DryRun'
