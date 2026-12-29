@echo off
title Boss Party
set "SELF=%~f0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "iex ((Get-Content -Raw -LiteralPath $env:SELF) -split '#PS#')[-1]"
if not defined NOPAUSE pause
exit /b
#PS#
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
try {
  if (Get-Process hollow_knight -ErrorAction SilentlyContinue) { throw 'Close Hollow Knight first, then open this again.' }
  $roots = @()
  foreach ($k in 'HKCU:\Software\Valve\Steam','HKLM:\SOFTWARE\WOW6432Node\Valve\Steam') {
    $v = Get-ItemProperty $k -ErrorAction SilentlyContinue
    if ($v.SteamPath) { $roots += $v.SteamPath }; if ($v.InstallPath) { $roots += $v.InstallPath }
  }
  foreach ($r in @($roots)) {
    $f = Join-Path $r 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $f) { $roots += [regex]::Matches((Get-Content -Raw -LiteralPath $f), '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' } }
  }
  $mods = $roots | ForEach-Object { "$_\steamapps\common\Hollow Knight\hollow_knight_Data\Managed\Mods" } | Where-Object { Test-Path -LiteralPath "$_\HKMP" } | Select-Object -First 1
  if (-not $mods) { throw 'Could not find Hollow Knight with Easy HKMP in Steam. Install Easy HKMP first.' }
  $tmp = Join-Path $env:TEMP ('BossParty-' + [guid]::NewGuid()); New-Item -ItemType Directory $tmp | Out-Null
  Write-Host 'Downloading Boss Party...'
  Invoke-WebRequest -UseBasicParsing 'https://github.com/bear-is/boss-party/releases/latest/download/BossParty.zip' -OutFile "$tmp\BossParty.zip"
  Expand-Archive -LiteralPath "$tmp\BossParty.zip" -DestinationPath $mods -Force
  if (Test-Path -LiteralPath "$mods\HitFreezeFix") {
    New-Item -ItemType Directory -Force "$mods\Disabled" | Out-Null
    Move-Item -LiteralPath "$mods\HitFreezeFix" "$mods\Disabled\HitFreezeFix" -Force
  }
  if (-not (Test-Path -LiteralPath "$mods\BossParty\BossParty.dll")) { throw 'The mod did not arrive in the Mods folder.' }
  Write-Host ''; Write-Host 'Done! Boss Party is installed. Start Hollow Knight from Steam.' -ForegroundColor Green
} catch { Write-Host ''; Write-Host "Not installed: $($_.Exception.Message)" -ForegroundColor Red }
