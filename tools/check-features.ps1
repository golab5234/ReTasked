# tools/check-features.ps1 - validates docs/features.json: a feature may be passes:true only with proof.
#   kind "auto"   : a passed TRX method starts with the feature id and includes the recorded test id
#   kind "manual" : `evidence` is "relative/path|sha256" and the file exists with that SHA-256
#   every U-nn named in `source` must be state "passed" in the local register docs/PROGRESS.md (when present), and a passes:true
#   feature must say "U-nn passed" in its evidence (checked in CI too, where the local register is absent)
#   `accept` (a WHEN ... THEN ... sentence) must exist and be non-empty for every passes:true feature
#   PROMISES ARE IMMUTABLE: the file is compared with origin/main (HEAD before the first push). id, source, promise and kind of an existing entry never change,
#   entries are never removed, `test` and `accept` may be set once (empty -> text); only passes, verifiedAt and evidence change freely. New entries may be added.
#   A change of a promise is committed by the maintainer on main (tools/features.ps1 is the only writer).
# Exit 0 = consistent, 1 = problems (listed). Windows PowerShell 5.1 and Constrained Language Mode safe.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$fp = Join-Path $root 'docs/features.json'
if (-not (Test-Path -LiteralPath $fp)) { Write-Host 'check-features: docs/features.json missing' -ForegroundColor Red; exit 1 }
$problems = @()
# no @() around the pipeline: Windows PowerShell 5.1 emits a JSON array as ONE object, so wrapping would nest it
try { $feats = Get-Content -LiteralPath $fp -Raw | ConvertFrom-Json } catch { Write-Host ('check-features: invalid JSON: ' + $_) -ForegroundColor Red; exit 1 }

# passed tests from TRX files
$passed = @()
$trx = @(Get-ChildItem -Path (Join-Path $root 'artifacts') -Filter '*.trx' -Recurse -File -ErrorAction SilentlyContinue)
foreach ($f in $trx) {
  try {
    $x = [xml](Get-Content -LiteralPath $f.FullName -Raw)
    foreach ($r in $x.TestRun.Results.UnitTestResult) { if ($r.outcome -eq 'Passed') { $passed += [string]$r.testName } }
  } catch { }
}

# U register states from PROGRESS.md: lines like "| U-07 | what | when | state | evidence |"
$ustate = @{}
$pp = Join-Path $root 'docs/PROGRESS.md'
$hasRegister = Test-Path -LiteralPath $pp
if ($hasRegister) {
  foreach ($l in (Get-Content -LiteralPath $pp)) {
    if ($l -match '^\|\s*(U-\d\d)\s*\|') {
      $c = $l.Split('|')
      if ($c.Count -ge 5) { $ustate[$Matches[1]] = $c[4].Trim().ToLower() }
    }
  }
}

# immutability against the base version of the file (skipped when git or a base commit is not available yet)
$baseRef = ''
foreach ($cand in 'origin/main', 'HEAD') {
  if (-not $baseRef) {
    $okRef = (& git -C $root rev-parse --verify --quiet ($cand + '^{commit}') 2>$null)
    if ($LASTEXITCODE -eq 0 -and $okRef) { $baseRef = $cand }
  }
}
$baseText = ''
if ($baseRef) {
  $baseLines = @(& git -C $root show ($baseRef + ':docs/features.json') 2>$null)
  if ($LASTEXITCODE -eq 0 -and $baseLines.Count -gt 0) { $baseText = ($baseLines -join "`n") }
}
$nBase = 0
if ($baseText) {
  try { $baseFeats = $baseText | ConvertFrom-Json } catch { $baseFeats = @(); $problems += ('base features.json (' + $baseRef + ') is not valid JSON') }
  $cur = @{}
  foreach ($e in $feats) { $cur[[string]$e.id] = $e }
  foreach ($b in $baseFeats) {
    $nBase++
    $bid = [string]$b.id
    $c = $cur[$bid]
    if ($null -eq $c) { $problems += ($bid + ': entry removed (compared with ' + $baseRef + ')'); continue }
    foreach ($k in 'source', 'promise', 'kind') {
      if ([string]$b.$k -ne [string]$c.$k) { $problems += ($bid + ': ' + $k + ' changed since ' + $baseRef + ' - promises are immutable') }
    }
    foreach ($k in 'test', 'accept') {
      if ([string]$b.$k -and ([string]$b.$k -ne [string]$c.$k)) { $problems += ($bid + ': ' + $k + ' changed since ' + $baseRef + ' (it may only be set once, from empty)') }
    }
  }
}

$ids = @{}
foreach ($e in $feats) {
  $id = [string]$e.id
  if (-not $id) { $problems += 'entry without id'; continue }
  if ($ids.ContainsKey($id)) { $problems += ($id + ': duplicate id') }
  $ids[$id] = $true
  foreach ($k in 'source', 'promise', 'kind', 'test', 'accept', 'passes') { if ($null -eq $e.$k) { $problems += ($id + ': missing field ' + $k) } }
  if ($e.kind -ne 'auto' -and $e.kind -ne 'manual') { $problems += ($id + ': kind must be auto or manual') }
  if ($e.passes -ne $true) { continue }
  if (-not [string]$e.accept) { $problems += ($id + ': passes:true but the accept sentence (WHEN ... THEN ...) is empty') }
  if ($e.kind -eq 'auto') {
    $t = [string]$e.test
    $prefix = $id -replace '-', '_'
    if (-not $t) { $problems += ($id + ': passes:true but no test named') }
    elseif (@($passed | Where-Object { $_ -like ('*.' + $prefix + '_*') -and $_ -like ('*' + $t + '_*') }).Count -eq 0) { $problems += ($id + ': no passed test matches both the feature and "' + $t + '" in artifacts/**/*.trx') }
  } else {
    $ev = [string]$e.evidence
    $parts = $ev.Split('|')
    if ($parts.Count -ne 2 -or -not $parts[0] -or $parts[1].Length -ne 64) { $problems += ($id + ': manual passes:true needs evidence "path|sha256"') }
    else {
      $ep = Join-Path $root ($parts[0] -replace '/', '\')
      if (-not (Test-Path -LiteralPath $ep)) { $problems += ($id + ': evidence file missing: ' + $parts[0]) }
      else {
        $h = (Get-FileHash -LiteralPath $ep -Algorithm SHA256).Hash
        if ($h.ToLower() -ne $parts[1].ToLower()) { $problems += ($id + ': evidence SHA-256 differs from the file') }
      }
    }
  }
  $refs = @(([string]$e.source) | Select-String -Pattern 'U-\d\d' -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Value } | Select-Object -Unique)
  foreach ($u in $refs) {
    # Checked everywhere, also in CI without the local register: the evidence must name the item as passed ("U-06 passed").
    if ($e.passes -eq $true -and ([string]$e.evidence).IndexOf($u + ' passed') -lt 0) { $problems += ($id + ': passes:true but the evidence does not say "' + $u + ' passed"') }
    if (-not $hasRegister) { continue }
    $st = $ustate[$u]
    if ($st -ne 'passed') { $problems += ($id + ': depends on ' + $u + ' which is "' + $st + '" (must be passed)') }
  }
}

if ($problems.Count -gt 0) {
  Write-Host ('check-features: ' + $problems.Count + ' problem(s)') -ForegroundColor Red
  foreach ($p in ($problems | Select-Object -First 30)) { Write-Host ('  ' + $p) -ForegroundColor Red }
  exit 1
}
$np = @($feats | Where-Object { $_.passes -eq $true }).Count
$cmp = 'no base to compare'
if ($baseText) { $cmp = ('promises unchanged vs ' + $baseRef + ', ' + $nBase + ' entries') }
Write-Host ('check-features: OK (' + $np + ' of ' + $feats.Count + ' features pass; ' + $cmp + ')')
exit 0
