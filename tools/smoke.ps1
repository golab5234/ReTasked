# tools/smoke.ps1 - PROOF THAT THE APP REALLY RUNS (unit tests alone are not evidence). From M1a on, run it before new work and before a feature is marked done.
# It starts the REAL built ReTasked.exe with `--smoke <folder>`: the app starts normally (main window, tray icon, hooks), writes <folder>/smoke.json and a PNG
# of its own main window (RenderTargetBitmap inside the app, so no .NET calls are needed here) and exits by itself within a few seconds.
# This script then checks the exit code and smoke.json. The PNG is the screenshot evidence: read it with the Read tool for UI work.
# smoke.json fields (written by the app): ok (true/false), version, mainWindowShown, trayCreated, hooksInstalled, screenshot (file name), errors (list).
#   smoke.ps1                -> skipped with a note while no ReTasked.exe is built (before M1a), exit 0
#   smoke.ps1 -Require       -> missing exe is a failure (use from M1a on)
#   smoke.ps1 -Exe <path>    -> test this exe instead of the newest build under src/
# Needs an interactive desktop session. Windows PowerShell 5.1 and Constrained Language Mode safe (cmdlets and property reads only, no method calls on .NET objects).
param([switch]$Require, [string]$Exe = '', [int]$TimeoutSec = 30)
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts/smoke'
New-Item -ItemType Directory -Force -Path $out | Out-Null
if (-not $Exe) {
  $cand = @(Get-ChildItem -Path (Join-Path $root 'src') -Filter 'ReTasked.exe' -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.FullName -match '\\bin\\' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1)
  if ($cand.Count -gt 0) { $Exe = $cand[0].FullName }
}
if (-not $Exe -or -not (Test-Path -LiteralPath $Exe)) {
  if ($Require) { Write-Host 'smoke: FAIL - no built ReTasked.exe under src (run tools/verify.ps1 -Fast first)' -ForegroundColor Red; exit 1 }
  Write-Host 'smoke: no ReTasked.exe built yet - skipped (from M1a use -Require)' -ForegroundColor Yellow
  exit 0
}
Get-ChildItem -Path $out -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
$p = Start-Process -FilePath $Exe -ArgumentList @('--smoke', ('"' + $out + '"')) -PassThru
$null = $p.Handle
$p | Wait-Process -Timeout $TimeoutSec -ErrorAction SilentlyContinue
if (-not $p.HasExited) {
  Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
  Write-Host ('smoke: FAIL - the app did not exit by itself within ' + $TimeoutSec + ' s (killed)') -ForegroundColor Red
  exit 1
}
$problems = @()
if ($p.ExitCode -ne 0) { $problems += ('exit code ' + $p.ExitCode) }
$jp = Join-Path $out 'smoke.json'
if (-not (Test-Path -LiteralPath $jp)) {
  $problems += 'smoke.json was not written'
} else {
  try { $j = Get-Content -LiteralPath $jp -Raw | ConvertFrom-Json } catch { $j = $null; $problems += 'smoke.json is not valid JSON' }
  if ($null -ne $j) {
    if ($j.ok -ne $true) { $problems += 'ok is not true' }
    if ($j.mainWindowShown -ne $true) { $problems += 'main window not shown' }
    if (-not $j.screenshot -or -not (Test-Path -LiteralPath (Join-Path $out ([string]$j.screenshot)))) { $problems += 'screenshot PNG missing' }
    foreach ($e in @($j.errors)) { if ($e) { $problems += ('app error: ' + [string]$e) } }
  }
}
if ($problems.Count -gt 0) {
  Write-Host ('smoke: FAIL - ' + ($problems -join '; ') + ' (see artifacts/smoke)') -ForegroundColor Red
  exit 1
}
Write-Host ('smoke: OK - the app started and exited cleanly; evidence: artifacts/smoke/smoke.json and ' + [string]$j.screenshot) -ForegroundColor Green
exit 0
