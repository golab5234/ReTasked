# tools/verify.ps1 - the full local check: build without warnings + tests + repo hygiene + features check.
# Errors only on screen; the full log is in artifacts/verify.log (UTF-8). Exit code 0 = green.
# Windows PowerShell 5.1 and Constrained Language Mode safe (no Add-Type, no classes, no static .NET calls).
# Keep: exit codes, log location, errors-only output.
# TRX files are required by tools/check-features.ps1. The switch depends on the test runner: xunit.v3 on Microsoft Testing Platform (the chosen runner)
# uses --report-trx (extension Microsoft.Testing.Extensions.TrxReport, MTP runner enabled for `dotnet test` in global.json); classic VSTest uses --logger trx.
# $useMtp selects the switch.
# Guardrails (section 1b): warnings and analyzers are never silenced (counts compared with docs/suppressions-baseline.txt), packages are pinned centrally
# (Directory.Packages.props, nuget.config source mapping) and NuGet audit errors NU1903/NU1904 stop the build. A real app run is tools/smoke.ps1 (from M1a).
param([switch]$Fast)
$ErrorActionPreference = 'Continue'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'  # stable English output for the log filter on a localised Windows
$useMtp = $true
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
New-Item -ItemType Directory -Force -Path (Join-Path $root 'artifacts') | Out-Null
$log = Join-Path $root 'artifacts/verify.log'
Set-Content -LiteralPath $log -Value ('verify started ' + (Get-Date -Format 's')) -Encoding UTF8
$fail = @()

# Windows PowerShell 5.1 redirection (>>) writes UTF-16: always pipe through Add-Content with one explicit encoding, or Select-String finds nothing.
function Run-Logged([string]$title, [scriptblock]$cmd) {
  Add-Content -LiteralPath $log -Value ('--- ' + $title) -Encoding UTF8
  & $cmd 2>&1 | ForEach-Object { "$_" } | Add-Content -LiteralPath $log -Encoding UTF8
  $code = $LASTEXITCODE
  if ($code -ne 0) { $script:fail += $title; Write-Host ('FAIL: ' + $title + ' (exit ' + $code + ')') -ForegroundColor Red }
}

# 1. repo hygiene: files that must never be tracked; binary files only inside the allow-list
$tracked = @(& git ls-files 2>$null)
$forbidden = @($tracked | Where-Object { ($_ -match '(^samples/|(^|/)\.env($|\.(?!example$))|\.pfx$|\.snk$|\.p12$|id_rsa)') -or ($_ -match '\.rec$' -and $_ -notmatch '^tests/data/synthetic-[^/]*\.rec$') })
if ($forbidden.Count -gt 0) { $fail += 'forbidden files tracked'; Write-Host ('FAIL: tracked but forbidden: ' + ($forbidden -join ', ')) -ForegroundColor Red }
$ignoredTracked = @(& git ls-files -ci --exclude-standard 2>$null)
if ($ignoredTracked.Count -gt 0) { $fail += 'ignored files tracked'; Write-Host ('FAIL: tracked files that match an ignore rule (.gitignore or .git/info/exclude): ' + ($ignoredTracked -join ', ')) -ForegroundColor Red }
$blobs = @($tracked | Where-Object { $_ -match '\.(exe|dll|msi|msix|zip|7z|cab|nupkg|pdb|bin|dat|png|ico|jpg|jpeg|gif)$' -and $_ -notmatch '^(docs/screenshots/|assets/|tests/data/|installer/(assets|icons)/)' })
if ($blobs.Count -gt 0) { $fail += 'binary files outside the allow-list'; Write-Host ('FAIL: tracked binary files outside docs/screenshots, assets, tests/data, installer assets: ' + ($blobs -join ', ')) -ForegroundColor Red }

# 1b. guardrails against silenced warnings (counts may only go down; raising docs/suppressions-baseline.txt needs the maintainer)
function Count-In([string[]]$include, [string]$pattern) {
  $n = 0
  $files = @(Get-ChildItem -Path $root -Include $include -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\(bin|obj|artifacts|\.git|samples)\\' })
  foreach ($f in $files) { $n += @(Select-String -LiteralPath $f.FullName -Pattern $pattern -ErrorAction SilentlyContinue).Count }
  return $n
}
$base = @{}
$bp = Join-Path $root 'docs/suppressions-baseline.txt'
if (Test-Path -LiteralPath $bp) {
  foreach ($l in (Get-Content -LiteralPath $bp)) { if ($l -match '^\s*(\w+)\s*=\s*(\d+)\s*$') { $base[$Matches[1]] = [int]$Matches[2] } }
}
$now = @{}
$now['pragma'] = Count-In @('*.cs') '#\s*pragma\s+warning\s+disable'
$now['suppress'] = Count-In @('*.cs') 'SuppressMessage'
$now['nowarn'] = Count-In @('*.csproj', '*.props', '*.targets') 'NoWarn|WarningsNotAsErrors|TreatWarningsAsErrors>\s*false'
$now['skip'] = Count-In @('*.cs') 'Skip\s*=|\[Ignore|SkippableFact|Assert\.Skip'
$now['severity'] = Count-In @('.editorconfig', '.globalconfig', '*.globalconfig') 'severity\s*=\s*(none|silent|suggestion)'
foreach ($k in $now.Keys) {
  $allowed = 0
  if ($base.ContainsKey($k)) { $allowed = $base[$k] }
  if ($now[$k] -gt $allowed) { $fail += ('suppressions: ' + $k); Write-Host ('FAIL: ' + $k + ' silencing grew to ' + $now[$k] + ' (baseline ' + $allowed + '): fix the cause, never silence a warning, a test or an analyzer') -ForegroundColor Red }
}

# 2. build and tests (skipped while no solution exists, e.g. in an empty checkout)
$sln = @(Get-ChildItem -Path $root -Include '*.sln', '*.slnx' -Recurse -Depth 2 -File -ErrorAction SilentlyContinue | Select-Object -First 1)
if ($sln.Count -eq 0) {
  Write-Host 'verify: no solution yet - build and tests skipped' -ForegroundColor Yellow
} else {
  $s = $sln[0].FullName
  # central package management and audit as errors 
  $dbp = Join-Path $root 'Directory.Build.props'
  $dpp = Join-Path $root 'Directory.Packages.props'
  $ngc = Join-Path $root 'nuget.config'
  if (-not ((Test-Path -LiteralPath $dbp) -and (Test-Path -LiteralPath $dpp) -and (Test-Path -LiteralPath $ngc))) {
    $fail += 'package guardrails files'; Write-Host 'FAIL: Directory.Build.props, Directory.Packages.props and nuget.config must exist (central package versions, audit as errors, source mapping)' -ForegroundColor Red
  } else {
    $t1 = Get-Content -LiteralPath $dbp -Raw
    $t2 = Get-Content -LiteralPath $dpp -Raw
    $t3 = Get-Content -LiteralPath $ngc -Raw
    if ($t1 -notmatch 'TreatWarningsAsErrors\s*>\s*true') { $fail += 'TreatWarningsAsErrors'; Write-Host 'FAIL: Directory.Build.props must set TreatWarningsAsErrors to true' -ForegroundColor Red }
    if (($t1 -notmatch 'NU1903') -or ($t1 -notmatch 'NU1904')) { $fail += 'NuGet audit errors'; Write-Host 'FAIL: Directory.Build.props must list NU1903 and NU1904 in WarningsAsErrors (vulnerable packages break the build)' -ForegroundColor Red }
    if ($t2 -notmatch 'ManagePackageVersionsCentrally\s*>\s*true') { $fail += 'central package management'; Write-Host 'FAIL: Directory.Packages.props must set ManagePackageVersionsCentrally to true' -ForegroundColor Red }
    if ($t3 -notmatch 'packageSourceMapping') { $fail += 'package source mapping'; Write-Host 'FAIL: nuget.config needs packageSourceMapping (nuget.org only)' -ForegroundColor Red }
    $verRefs = @(Get-ChildItem -Path $root -Include '*.csproj' -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } | Select-String -Pattern '<PackageReference[^>]*\sVersion(Override)?\s*=')
    if ($verRefs.Count -gt 0) { $fail += 'package versions outside Directory.Packages.props'; Write-Host ('FAIL: PackageReference with a version in ' + $verRefs[0].Path + ' - versions live only in Directory.Packages.props (use the nuget-pin-check skill)') -ForegroundColor Red }
  }
  $res = Join-Path $root 'artifacts/test-results'
  Run-Logged 'dotnet build' { & dotnet build $s -c Release --nologo -v q -warnaserror }
  if (-not $Fast) {
    # stale TRX files would count as proof in check-features.ps1; MTP mode takes the solution only through --solution and rejects --nologo
    Remove-Item -LiteralPath $res -Recurse -Force -ErrorAction SilentlyContinue
    if ($useMtp) { Run-Logged 'dotnet test' { & dotnet test --solution $s -c Release --no-build --results-directory $res --report-trx } }
    else { Run-Logged 'dotnet test' { & dotnet test $s -c Release --no-build --nologo --results-directory $res --logger 'trx' } }
  }
  $errs = @(Select-String -LiteralPath $log -Pattern ' error |Failed!|Failed\s' -ErrorAction SilentlyContinue | Select-Object -First 25)
  foreach ($e in $errs) { Write-Host ('  ' + $e.Line.Trim()) -ForegroundColor Red }
}

# 3. docs/features.json against the test results (not in -Fast)
if (-not $Fast) {
  & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'check-features.ps1')
  if ($LASTEXITCODE -ne 0) { $fail += 'check-features' }
}

if ($fail.Count -gt 0) { Write-Host ('verify: RED - ' + ($fail -join '; ') + ' (log: artifacts/verify.log)') -ForegroundColor Red; exit 1 }
Write-Host 'verify: GREEN' -ForegroundColor Green
exit 0
