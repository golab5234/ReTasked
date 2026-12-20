# tools/build-installer.ps1 - publishes the program and builds the NSIS installer and the portable ZIP into artifacts/release.
#   build-installer.ps1                       -> release publish + ReTasked-<version>-setup-x64.exe + ReTasked-<version>-portable-x64.zip
#   -Slim                                     -> framework-dependent setup and ZIP in artifacts/slim (requires .NET Desktop Runtime 10 x64)
#   -TestNames                                -> installer with test registry/shortcut names (tests never touch a real installation); no ZIP
#   -ExportUninst <file>                      -> pass 1 of the signed route: also writes the unsigned uninstaller to <file>
#   -ImportUninst <file>                      -> pass 2: packs the signed uninstaller (File) instead of generating one
#   -SkipPublish [-AppDir <folder>]           -> reuse a published program folder (default <OutDir>/app) instead of publishing again
# Windows PowerShell 5.1 and Constrained Language Mode safe (cmdlets, string and regex operators, [int]; no Add-Type, no .NET method calls on objects).
param([switch]$TestNames, [string]$ExportUninst = '', [string]$ImportUninst = '', [switch]$SkipPublish, [string]$OutDir = '', [string]$AppDir = '', [switch]$Slim)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
if ($Slim -and -not $OutDir) { $OutDir = Join-Path $root 'artifacts/slim' }
if (-not $OutDir) { $OutDir = Join-Path $root 'artifacts/release' }
$app = Join-Path $OutDir 'app'
if ($AppDir) { $app = $AppDir }
$gen = Join-Path $OutDir 'gen'
New-Item -ItemType Directory -Force -Path $OutDir, $gen | Out-Null

function Fail([string]$msg) { Write-Host ('build-installer: FAIL - ' + $msg) -ForegroundColor Red; exit 1 }

# version from Directory.Build.props (the release pipeline asserts tag == this value)
$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
if ($props -notmatch '<VersionPrefix>(\d+\.\d+\.\d+)</VersionPrefix>') { Fail 'VersionPrefix not found in Directory.Build.props' }
$version = $Matches[1]
$package = 'ReTasked-' + $version
$publishArgs = @()
if ($Slim) {
  $package += '-slim'
  # Restore the normal locked graph, changing deployment mode only for publish.
  if (-not $SkipPublish) {
    & dotnet restore (Join-Path $root 'src/ReTasked/ReTasked.csproj') --locked-mode -v q
    if ($LASTEXITCODE -ne 0) { Fail 'locked restore failed' }
  }
  $publishArgs = @('--no-restore', ('-p:DirectoryBuildTargetsPath=' + (Join-Path $PSScriptRoot 'slim.targets')))
}

# NSIS >= 3.12 (CVE-2026-42171 is fixed from 3.12); CI pins 3.13.0
$makensis = ''
$cmd = Get-Command makensis -ErrorAction SilentlyContinue
if ($cmd) { $makensis = $cmd.Source }
if (-not $makensis) {
  foreach ($c in @('C:\Program Files (x86)\NSIS\makensis.exe', 'C:\Program Files\NSIS\makensis.exe')) { if (Test-Path -LiteralPath $c) { $makensis = $c; break } }
}
if (-not $makensis) { Fail 'makensis not found (choco install nsis --version 3.13.0 -y)' }
$nv = (& $makensis /VERSION | Select-Object -First 1) -join ''
if ($nv -notmatch 'v?(\d+)\.(\d+)') { Fail ('cannot parse makensis /VERSION: ' + $nv) }
if (([int]$Matches[1] -lt 3) -or (([int]$Matches[1] -eq 3) -and ([int]$Matches[2] -lt 12))) { Fail ('NSIS ' + $nv + ' is older than 3.12') }

# the installer scripts must stay plugin free (Smart App Control checks every extracted plugin DLL)
$plug = @(Select-String -Path (Join-Path $root 'installer/*.nsi'), (Join-Path $root 'installer/*.nsh'), (Join-Path $root 'installer/lang/*.nsh') -Pattern '^[^;#]*\w+::\w+' -ErrorAction SilentlyContinue)
if ($plug.Count -gt 0) { Fail ('plugin call in an installer script: ' + $plug[0].Line) }

if (-not $SkipPublish) {
  if (Test-Path -LiteralPath $app) { Remove-Item -LiteralPath $app -Recurse -Force }
  & dotnet publish (Join-Path $root 'src/ReTasked/ReTasked.csproj') -c Release -o $app --nologo -v q @publishArgs
  if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish of the program failed' }
  $helperTmp = Join-Path $OutDir 'helper'
  if (Test-Path -LiteralPath $helperTmp) { Remove-Item -LiteralPath $helperTmp -Recurse -Force }
  & (Join-Path $PSScriptRoot 'publish-helper.ps1') -Out $helperTmp -Slim:$Slim
  if ($LASTEXITCODE -ne 0) { Fail 'publish of the input helper failed' }
  Copy-Item -LiteralPath (Join-Path $helperTmp 'ReTasked.InputHelper.exe') -Destination $app -Force
  # symbols, and the helper's loose build files: the helper is the one single-file exe next to the program
  Get-ChildItem -LiteralPath $app -Recurse -File | Where-Object { $_.Name -match '\.pdb$|^ReTasked\.InputHelper\.(dll|runtimeconfig\.json|deps\.json)$' } | Remove-Item -Force
  # licence texts travel with the program
  Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $app 'LICENSE.txt') -Force
  Copy-Item -LiteralPath (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination $app -Force
  $nugetRoot = $env:NUGET_PACKAGES
  if (-not $nugetRoot) { $nugetRoot = Join-Path $env:USERPROFILE '.nuget\packages' }
  $dn = @(Get-ChildItem -LiteralPath (Join-Path $nugetRoot 'microsoft.netcore.app.runtime.win-x64') -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
  if ($dn.Count -eq 0 -or -not (Test-Path -LiteralPath (Join-Path $dn[0].FullName 'THIRD-PARTY-NOTICES.TXT'))) { Fail 'the .NET runtime pack with THIRD-PARTY-NOTICES.TXT is not in the NuGet cache' }
  Copy-Item -LiteralPath (Join-Path $dn[0].FullName 'THIRD-PARTY-NOTICES.TXT') -Destination (Join-Path $app 'THIRD-PARTY-NOTICES-DOTNET.txt') -Force
}
if (-not (Test-Path -LiteralPath (Join-Path $app 'ReTasked.exe'))) { Fail 'artifacts/release/app has no ReTasked.exe' }
if ($Slim -and (Test-Path -LiteralPath (Join-Path $app 'coreclr.dll'))) { Fail 'slim package contains the runtime' }

# file lists for the installer and the uninstaller (the uninstaller removes exactly what was installed)
$appFull = (Resolve-Path -LiteralPath $app).Path
$files = @(Get-ChildItem -LiteralPath $appFull -Recurse -File | Sort-Object FullName)
$inst = @()
$uninst = @()
$dirs = @()
$lastDir = ''
foreach ($f in $files) {
  $rel = $f.FullName.Substring($appFull.Length + 1)
  $dir = Split-Path -Parent $rel
  if ($f.FullName -match '\$') { Fail ('a file name contains a dollar sign: ' + $rel) }
  if ($dir -ne $lastDir) {
    if ($dir) { $inst += ('  SetOutPath "$INSTDIR\' + $dir + '"') } else { $inst += '  SetOutPath "$INSTDIR"' }
    $lastDir = $dir
  }
  if ($dir -and ($dirs -notcontains $dir)) { $dirs += $dir }
  $inst += ('  File "' + $f.FullName + '"')
  $uninst += ('  Delete "$INSTDIR\' + $rel + '"')
}
foreach ($d in @($dirs | Sort-Object -Descending)) { $uninst += ('  RMDir "$INSTDIR\' + $d + '"') }
$inst += '  SetOutPath "$INSTDIR"'
$filesInstall = Join-Path $gen 'files-install.nsh'
$filesUninstall = Join-Path $gen 'files-uninstall.nsh'
Set-Content -LiteralPath $filesInstall -Value $inst -Encoding ASCII
Set-Content -LiteralPath $filesUninstall -Value $uninst -Encoding ASCII

$name = $package + '-setup-x64.exe'
if ($TestNames) { $name = $package + '-setup-x64-TEST.exe' }
$args = @('/V2', ('/DVERSION=' + $version), ('/DSRCDIR=' + $appFull), ('/DFILES_INSTALL=' + $filesInstall), ('/DFILES_UNINSTALL=' + $filesUninstall), ('/DOUTDIR=' + $OutDir), ('/DOUTNAME=' + $name))
if ($TestNames) { $args += '/DTEST_NAMES' }
if ($ExportUninst) { $args += ('/DEXPORT_UNINST=' + $ExportUninst) }
if ($ImportUninst) { $args += ('/DIMPORT_UNINST=' + $ImportUninst) }
$args += (Join-Path $root 'installer/ReTasked.nsi')
& $makensis @args
if ($LASTEXITCODE -ne 0) { Fail 'makensis failed' }
$setup = Join-Path $OutDir $name
if (-not (Test-Path -LiteralPath $setup)) { Fail ('installer not produced: ' + $setup) }

if (-not $TestNames) {
  $zip = Join-Path $OutDir ($package + '-portable-x64.zip')
  if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
  & (Join-Path $env:SystemRoot 'System32\tar.exe') -a -c -f $zip -C $appFull .
  if ($LASTEXITCODE -ne 0) { Fail 'portable zip failed' }
  Write-Host ('build-installer: OK ' + $zip)
}
Write-Host ('build-installer: OK ' + $setup + ' (' + [int]((Get-Item -LiteralPath $setup).Length / 1MB) + ' MB)')
exit 0
