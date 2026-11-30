@echo off
rem Hosts API 1 and API 2 in IIS (one site + one application pool each) instead of Windows services. Asks for administrator rights if needed.
net session >nul 2>&1
if errorlevel 1 (
  echo Asking for administrator rights...
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-IIS.ps1"
echo.
pause
