# tools/installer-test.ps1 - runs the TEST build of the installer (tools/build-installer.ps1 -TestNames) silently and checks, then uninstalls and checks again:
#   - nothing is written to HKLM or to Program Files / Program Files (x86) / ProgramData (names before and after must be equal)
#   - after install: program files, per-user shortcut, uninstall entry, ProgID, extension, .rec OpenWithProgids value
#   - a second install preserves unrelated files and uninstall preserves other extension registrations
#   - after the default silent uninstall: all of that is gone, the user's settings folder is still there (the data option is off by default)
# The test build uses its own names (ReTasked-Test, .retasktest, ReTasked.MacroTest) so a real installation is never touched.
# Exit 0 = pass. Windows PowerShell 5.1 and Constrained Language Mode safe.
param([string]$Setup = '', [switch]$Smoke)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$fail = @()
function Check([bool]$ok, [string]$what) { if (-not $ok) { $script:fail += $what; Write-Host ('installer-test: FAIL - ' + $what) -ForegroundColor Red } }

if (-not $Setup) {
  $c = @(Get-ChildItem -LiteralPath (Join-Path $root 'artifacts/release') -Filter 'ReTasked-*-setup-x64-TEST.exe' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)
  if ($c.Count -eq 0) { Write-Host 'installer-test: FAIL - no test installer; run tools/build-installer.ps1 -TestNames' -ForegroundColor Red; exit 1 }
  $Setup = $c[0].FullName
}
$unKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ReTasked-Test'
$appKey = 'HKCU:\Software\ReTasked-Test'
$progKey = 'HKCU:\Software\Classes\ReTasked.MacroTest'
$extKey = 'HKCU:\Software\Classes\.retasktest'
$recKey = 'HKCU:\Software\Classes\.rec\OpenWithProgids'
$lnk = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\ReTasked (test).lnk'
$dataDir = Join-Path $env:LOCALAPPDATA 'ReTasked-Test'
$inst = Join-Path (($env:TEMP + '\')) ('retasked-installer-test-' + [string](Get-Random) + '\ReTasked')

function Machine-State {
  $s = @()
  foreach ($d in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData)) {
    if ($d -and (Test-Path -LiteralPath $d)) { $s += @(Get-ChildItem -LiteralPath $d -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }) }
  }
  foreach ($k in @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\Classes')) {
    $s += @(Get-ChildItem -LiteralPath $k -ErrorAction SilentlyContinue | ForEach-Object { $_.PSChildName } | Where-Object { $_ -match 'ReTasked|retask' })
  }
  $s += @(Get-ChildItem -LiteralPath 'HKLM:\SOFTWARE' -ErrorAction SilentlyContinue | ForEach-Object { $_.PSChildName } | Where-Object { $_ -match 'ReTasked' })
  return @($s | Sort-Object)
}
function Has-Value([string]$key, [string]$name) {
  $item = Get-ItemProperty -LiteralPath $key -Name $name -ErrorAction SilentlyContinue
  return [bool]$item
}

# leftovers of an earlier failed run
foreach ($k in @($unKey, $appKey, $progKey, $extKey)) { if (Test-Path -LiteralPath $k) { Remove-Item -LiteralPath $k -Recurse -Force } }
if (Test-Path -LiteralPath $lnk) { Remove-Item -LiteralPath $lnk -Force }
if (Has-Value $recKey 'ReTasked.MacroTest') { Remove-ItemProperty -LiteralPath $recKey -Name 'ReTasked.MacroTest' }

$before = Machine-State
$recBefore = @()
if (Test-Path -LiteralPath $recKey) { $recBefore = @((Get-Item -LiteralPath $recKey).Property) }

# install: /D must be the last argument and unquoted
$p = Start-Process -FilePath $Setup -ArgumentList @('/S', ('/D=' + $inst)) -PassThru -Wait
Check ($p.ExitCode -eq 0) ('silent install exit code ' + $p.ExitCode)
Check (Test-Path -LiteralPath (Join-Path $inst 'ReTasked.exe')) 'ReTasked.exe installed'
Check (Test-Path -LiteralPath (Join-Path $inst 'ReTasked.InputHelper.exe')) 'ReTasked.InputHelper.exe installed'
Check (Test-Path -LiteralPath (Join-Path $inst 'Uninstall.exe')) 'Uninstall.exe written'
Check (Test-Path -LiteralPath $lnk) 'Start Menu shortcut (current user)'
Check (Test-Path -LiteralPath $unKey) 'uninstall entry in HKCU'
Check ((Get-ItemProperty -LiteralPath $appKey -Name CheckUpdates).CheckUpdates -eq 0) 'silent install leaves update checks off'
if (Test-Path -LiteralPath $unKey) {
  $u = Get-ItemProperty -LiteralPath $unKey
  Check ($u.DisplayVersion -match '^\d+\.\d+\.\d+$') 'uninstall entry has a DisplayVersion'
  Check ($u.QuietUninstallString -like '*Uninstall.exe*/S') 'uninstall entry has a QuietUninstallString'
  Check ($u.InstallLocation -eq $inst) 'uninstall entry InstallLocation'
}
Check (Test-Path -LiteralPath $progKey) 'ProgID key'
Check (Test-Path -LiteralPath $extKey) 'extension key'
Check (Has-Value $recKey 'ReTasked.MacroTest') '.rec OpenWithProgids value'
$during = Machine-State
Check (($before -join '|') -eq ($during -join '|')) 'HKLM, Program Files or ProgramData changed during install'

# Upgrade must leave unrelated files and other applications' registrations alone.
$foreign = Join-Path $inst 'other.json'
Set-Content -LiteralPath $foreign -Value '{}' -Encoding ASCII
$p = Start-Process -FilePath $Setup -ArgumentList @('/S', ('/D=' + $inst)) -PassThru -Wait
Check ($p.ExitCode -eq 0) 'silent upgrade'
Check (Test-Path -LiteralPath $foreign) 'upgrade preserves unrelated JSON'
if (Test-Path -LiteralPath $foreign) { Remove-Item -LiteralPath $foreign }
$openWith = Join-Path $extKey 'OpenWithProgids'
New-ItemProperty -LiteralPath $openWith -Name 'Other.Test' -Value 'test' -PropertyType String -Force | Out-Null

if ($Smoke) {
  $out = Join-Path $root 'artifacts/smoke-installed'
  & (Join-Path $PSScriptRoot 'smoke.ps1') -Require -Exe (Join-Path $inst 'ReTasked.exe')
  Check ($LASTEXITCODE -eq 0) 'the installed program passes the smoke run'
}

# user data that must survive the default uninstall
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
Set-Content -LiteralPath (Join-Path $dataDir 'settings.json') -Value '{}' -Encoding ASCII

# uninstall the way Windows and winget do it: the quiet command, no _?= (the uninstaller relaunches itself from a temp copy and returns at once)
$null = Start-Process -FilePath (Join-Path $inst 'Uninstall.exe') -ArgumentList @('/S') -PassThru -Wait
$gone = $false
for ($i = 0; $i -lt 60; $i++) {
  if (-not (Test-Path -LiteralPath (Join-Path $inst 'ReTasked.exe')) -and -not (Test-Path -LiteralPath $unKey)) { $gone = $true; break }
  Start-Sleep -Milliseconds 500
}
Check $gone 'uninstall finished within 30 s'
Start-Sleep -Seconds 1
Check (-not (Test-Path -LiteralPath $inst)) 'install folder removed'
Check (-not (Test-Path -LiteralPath $lnk)) 'shortcut removed'
Check (-not (Test-Path -LiteralPath $unKey)) 'uninstall entry removed'
Check (-not (Test-Path -LiteralPath $appKey)) 'app key removed'
Check (-not (Test-Path -LiteralPath $progKey)) 'ProgID key removed'
Check (Has-Value $openWith 'Other.Test') 'other extension registrations survive'
Check (-not (Has-Value $openWith 'ReTasked.MacroTest')) 'our extension registration removed'
if (Test-Path -LiteralPath $extKey) {
  Check (-not (Get-ItemProperty -LiteralPath $extKey).'(default)') 'extension default removed'
  Remove-Item -LiteralPath $extKey -Recurse -Force
}
Check (-not (Has-Value $recKey 'ReTasked.MacroTest')) '.rec OpenWithProgids value removed'
$recAfter = @()
if (Test-Path -LiteralPath $recKey) { $recAfter = @((Get-Item -LiteralPath $recKey).Property) }
Check ((($recBefore | Sort-Object) -join '|') -eq (($recAfter | Sort-Object) -join '|')) 'other .rec OpenWithProgids values are unchanged'
Check (Test-Path -LiteralPath (Join-Path $dataDir 'settings.json')) 'settings survive the default uninstall'
$after = Machine-State
Check (($before -join '|') -eq ($after -join '|')) 'HKLM, Program Files or ProgramData changed after uninstall'

# cleanup
if (Test-Path -LiteralPath $dataDir) { Remove-Item -LiteralPath $dataDir -Recurse -Force }
$parent = Split-Path -Parent $inst
if (Test-Path -LiteralPath $parent) { Remove-Item -LiteralPath $parent -Recurse -Force -ErrorAction SilentlyContinue }

if ($fail.Count -gt 0) { Write-Host ('installer-test: FAILED ' + $fail.Count + ' checks') -ForegroundColor Red; exit 1 }
Write-Host 'installer-test: OK (silent install, registry and folders, silent uninstall)'
exit 0
