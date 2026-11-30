<#
.SYNOPSIS
  Hosts API 1 and API 2 in IIS: one site and one application pool each, instead of the Windows services.

.DESCRIPTION
  Reads each API's port and settings from its start script in this folder (Start-API1-Gateway.cmd, Start-API2-DataApi.cmd), then:
    - removes the Windows service of that API if it exists (ClassicMobileAPI1 / ClassicMobileAPI2), so the port is free for IIS
    - writes the settings into that API's web.config (IIS never serves web.config; keep this folder private all the same)
    - creates application pool  ClassicMobileV2_API1 / ClassicMobileV2_API2  (No Managed Code, always running, no idle shutdown)
    - creates site               ClassicMobileV2_API1 / ClassicMobileV2_API2  bound to http *:<port>, using that pool
    - lets the pool read its folder, opens the port in the Windows firewall, starts the site and checks /health
  Needs the ASP.NET Core 8 Hosting Bundle on the server (it adds the AspNetCoreModuleV2 that IIS uses to run the APIs).
  Safe to run again: the pool, site and web.config are replaced. An API whose folder and start script are both missing is skipped.

  -DryRun   shows what would be done (setting VALUES are never printed) and changes nothing; needs no administrator rights.
#>
param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$appcmd = "$env:windir\System32\inetsrv\appcmd.exe"

$apis = @(
    @{ Name = 'ClassicMobileV2_API1'; Dir = "$root\Gateway"; Exe = 'Mobile.Gateway.exe'; EnvFile = "$root\Start-API1-Gateway.cmd"; Service = 'ClassicMobileAPI1' },
    @{ Name = 'ClassicMobileV2_API2'; Dir = "$root\DataApi"; Exe = 'Mobile.DataApi.exe'; EnvFile = "$root\Start-API2-DataApi.cmd"; Service = 'ClassicMobileAPI2' }
)

function Read-Settings($file) {
    $env = @(); $port = $null
    foreach ($line in Get-Content $file) {
        if ($line -match '^\s*set\s+([A-Za-z0-9_]+)=(.*)$') { $env += [pscustomobject]@{ Name = $Matches[1]; Value = $Matches[2].TrimEnd() } }
        if ($line -match '--urls\s+http://[^:\s]+:(\d+)') { $port = [int]$Matches[1] }
    }
    [pscustomobject]@{ Env = $env; Port = $port }
}

function Invoke-AppCmd([string[]]$a, [switch]$Quiet) {
    $ErrorActionPreference = 'Continue'   # appcmd's own messages must not stop the script; its exit code is checked instead
    $o = & $appcmd @a 2>&1
    if ($LASTEXITCODE -ne 0 -and -not $Quiet) { throw "appcmd $($a -join ' ') failed: $o" }
    $o
}

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $DryRun -and -not $isAdmin) { throw 'Run this as Administrator (right-click Install-IIS.cmd -> Run as administrator).' }
if ($DryRun) { Write-Host '*** DRY RUN: nothing is changed, setting values are hidden ***' -ForegroundColor Yellow }

$hasIis = Test-Path $appcmd
# the Hosting Bundle puts Module V2 under Program Files and registers it with IIS; any of these marks it as installed
$hasModule = (Test-Path 'HKLM:\SOFTWARE\Microsoft\IIS Extensions\IIS AspNetCore Module V2') -or
             (Test-Path "$env:ProgramFiles\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll") -or
             (Test-Path "$env:windir\System32\inetsrv\aspnetcorev2.dll")
if ($hasIis -and -not $hasModule) { $hasModule = [bool]((& $appcmd list config -section:system.webServer/globalModules 2>$null) -match 'AspNetCoreModuleV2') }
Write-Host "IIS installed: $hasIis    ASP.NET Core Module V2 (Hosting Bundle): $hasModule"
if (-not $DryRun -and -not $hasIis) { throw 'IIS is not installed on this server.' }
if (-not $DryRun -and -not $hasModule) {
    throw 'The ASP.NET Core 8 Hosting Bundle is not installed. Download "ASP.NET Core Runtime 8.0.x - Windows Hosting Bundle" from https://dotnet.microsoft.com/download/dotnet/8.0, install it, run "iisreset", then run this again.'
}

foreach ($a in $apis) {
    Write-Host ''; Write-Host "== $($a.Name)" -ForegroundColor Cyan
    if (-not (Test-Path $a.Dir) -and -not (Test-Path $a.EnvFile)) { Write-Host '   not in this folder - skipped'; continue }
    if (-not (Test-Path "$($a.Dir)\$($a.Exe)")) { throw "Program not found: $($a.Dir)\$($a.Exe)" }
    if (-not (Test-Path $a.EnvFile)) { throw "Settings file not found: $($a.EnvFile)" }
    $cfg = Read-Settings $a.EnvFile
    if (-not $cfg.Port) { throw "No port (--urls http://0.0.0.0:PORT) found in $($a.EnvFile)" }
    $bad = $cfg.Env | Where-Object { $_.Value -eq '' -or $_.Value.StartsWith('<') }
    if ($bad) { throw "Fill in these settings in $(Split-Path $a.EnvFile -Leaf) first: $(($bad.Name) -join ', ')" }
    $fw = "Classic Mobile IIS $($a.Name) port $($cfg.Port)"

    Write-Host "   app pool     : $($a.Name)  (No Managed Code, always running, no idle shutdown)"
    Write-Host "   site         : $($a.Name)  http *:$($cfg.Port)  ->  $($a.Dir)"
    Write-Host "   settings     : $(($cfg.Env.Name) -join ', ')  (into web.config)"
    Write-Host "   replaces     : Windows service $($a.Service) if it exists"
    if ($DryRun) { continue }

    # 1. the Windows service of this API (it holds the port)
    if (Get-Service -Name $a.Service -ErrorAction SilentlyContinue) {
        Write-Host "   removing Windows service $($a.Service)..."
        Stop-Service -Name $a.Service -Force -ErrorAction SilentlyContinue
        sc.exe delete $a.Service | Out-Null
        1..20 | ForEach-Object { if (Get-Service -Name $a.Service -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 500 } }
        Get-NetFirewallRule -DisplayName "Classic Mobile $($a.Service) port *" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    }

    # 2. web.config with the settings
    $vars = ($cfg.Env | ForEach-Object { "          <environmentVariable name=`"$($_.Name)`" value=`"$([Security.SecurityElement]::Escape($_.Value))`" />" }) -join "`r`n"
    $xml = @"
<?xml version="1.0" encoding="utf-8"?>
<!-- Written by Install-IIS.ps1 from $(Split-Path $a.EnvFile -Leaf). PRIVATE: holds the settings below. IIS never serves this file. -->
<configuration>
  <location path="." inheritInChildApplications="false">
    <system.webServer>
      <handlers>
        <add name="aspNetCore" path="*" verb="*" modules="AspNetCoreModuleV2" resourceType="Unspecified" />
      </handlers>
      <aspNetCore processPath=".\$($a.Exe)" stdoutLogEnabled="false" stdoutLogFile=".\logs\stdout" hostingModel="inprocess">
        <environmentVariables>
$vars
        </environmentVariables>
      </aspNetCore>
      <security>
        <requestFiltering>
          <requestLimits maxAllowedContentLength="8388608" />
        </requestFiltering>
      </security>
    </system.webServer>
  </location>
</configuration>
"@
    Set-Content -Path "$($a.Dir)\web.config" -Value $xml -Encoding UTF8

    # 3. application pool
    Invoke-AppCmd @('stop', 'site', "/site.name:$($a.Name)") -Quiet | Out-Null
    Invoke-AppCmd @('delete', 'site', $a.Name) -Quiet | Out-Null
    Invoke-AppCmd @('delete', 'apppool', $a.Name) -Quiet | Out-Null
    Invoke-AppCmd @('add', 'apppool', "/name:$($a.Name)", '/managedRuntimeVersion:', '/managedPipelineMode:Integrated', '/startMode:AlwaysRunning') | Out-Null
    Invoke-AppCmd @('set', 'apppool', $a.Name, '/processModel.idleTimeout:00:00:00', '/recycling.periodicRestart.time:00:00:00') | Out-Null

    # 4. site on the port, in that pool
    Invoke-AppCmd @('add', 'site', "/name:$($a.Name)", "/bindings:http/*:$($cfg.Port):", "/physicalPath:$($a.Dir)") | Out-Null
    Invoke-AppCmd @('set', 'app', "$($a.Name)/", "/applicationPool:$($a.Name)") | Out-Null

    # 5. the pool may read its folder; the port is open in the Windows firewall
    icacls $a.Dir /grant "IIS AppPool\$($a.Name):(OI)(CI)RX" /T /Q | Out-Null
    # this site's rule for any earlier port is removed too (e.g. when API 2 moved from 95 to 94)
    Get-NetFirewallRule -DisplayName "Classic Mobile IIS $($a.Name) port *" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    New-NetFirewallRule -DisplayName $fw -Direction Inbound -Protocol TCP -LocalPort $cfg.Port -Action Allow | Out-Null

    # 6. start and check
    Invoke-AppCmd @('start', 'apppool', "/apppool.name:$($a.Name)") -Quiet | Out-Null
    Invoke-AppCmd @('start', 'site', "/site.name:$($a.Name)") -Quiet | Out-Null
    $ok = $false
    1..30 | ForEach-Object {
        if (-not $ok) { Start-Sleep -Seconds 1; try { $ok = ((Invoke-WebRequest "http://localhost:$($cfg.Port)/health" -UseBasicParsing -TimeoutSec 5).StatusCode -eq 200) } catch { } }
    }
    if ($ok) { Write-Host "   RUNNING in IIS - http://localhost:$($cfg.Port)/health answers ok" -ForegroundColor Green }
    else { Write-Host "   The site was created but /health did not answer. Open http://localhost:$($cfg.Port)/health on the server (500.30 / 500.19 = see Event Viewer > Application, source 'IIS AspNetCore Module V2')." -ForegroundColor Red }
}

Write-Host ''
if ($DryRun) { Write-Host 'Dry run finished. Run Install-IIS.cmd as administrator to set up IIS for real.' -ForegroundColor Yellow }
else {
    Write-Host 'Done. In IIS Manager: Sites and Application Pools now show ClassicMobileV2_API1 and ClassicMobileV2_API2 (ports as listed above).' -ForegroundColor Green
    Write-Host 'Manage them in IIS from now on (not in services.msc). The web.config files and the start scripts hold the passwords: keep this folder private.'
}
