# tools/release-assets.ps1 - checksums of the release assets.
#   release-assets.ps1 -Dir <folder> -Write    -> expects exactly ReTasked-<v>-setup-x64.exe and ReTasked-<v>-portable-x64.zip and writes SHA256SUMS next to them
#   release-assets.ps1 -Dir <folder> -Verify   -> checks every line of <folder>/SHA256SUMS against the files in <folder> (post-publication check)
# Format of SHA256SUMS: lowercase hex, two spaces, file name (what `sha256sum -c` reads). Windows PowerShell 5.1 and Constrained Language Mode safe.
param([Parameter(Mandatory = $true)][string]$Dir, [switch]$Write, [switch]$Verify)
$ErrorActionPreference = 'Stop'
# SHA-256 through certutil: Get-FileHash fails in Constrained Language Mode on this Windows PowerShell (its module creates a .NET hasher).
function Get-Sha256([string]$path) {
  $o = @(& certutil -hashfile $path SHA256)
  if ($LASTEXITCODE -ne 0 -or $o.Count -lt 2) { return '' }
  return (($o[1] -replace '\s', '').ToLower())
}
function Fail([string]$msg) { Write-Host ('release-assets: FAIL - ' + $msg) -ForegroundColor Red; exit 1 }
if (-not (Test-Path -LiteralPath $Dir)) { Fail ('no such folder: ' + $Dir) }
$sums = Join-Path $Dir 'SHA256SUMS'
if ($Write) {
  $setup = @(Get-ChildItem -LiteralPath $Dir -File | Where-Object { $_.Name -match '^ReTasked-\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?-setup-x64\.exe$' })
  $zip = @(Get-ChildItem -LiteralPath $Dir -File | Where-Object { $_.Name -match '^ReTasked-\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?-portable-x64\.zip$' })
  if ($setup.Count -ne 1) { Fail ('expected exactly one setup-x64.exe, found ' + $setup.Count) }
  if ($zip.Count -ne 1) { Fail ('expected exactly one portable-x64.zip, found ' + $zip.Count) }
  $lines = @()
  foreach ($f in @($setup[0], $zip[0])) {
    $h = Get-Sha256 $f.FullName
    if ($h.Length -ne 64) { Fail ('cannot hash ' + $f.Name) }
    $lines += ($h + '  ' + $f.Name)
  }
  Set-Content -LiteralPath $sums -Value $lines -Encoding ASCII
  Write-Host ('release-assets: wrote ' + $sums)
  foreach ($l in $lines) { Write-Host ('  ' + $l) }
  exit 0
}
if ($Verify) {
  if (-not (Test-Path -LiteralPath $sums)) { Fail 'SHA256SUMS missing' }
  $n = 0
  foreach ($l in (Get-Content -LiteralPath $sums)) {
    if (-not $l.Trim()) { continue }
    if ($l -notmatch '^([0-9a-f]{64})  (\S.*)$') { Fail ('bad line in SHA256SUMS: ' + $l) }
    $want = $Matches[1]
    $file = Join-Path $Dir $Matches[2]
    if (-not (Test-Path -LiteralPath $file)) { Fail ('listed file missing: ' + $Matches[2]) }
    $got = Get-Sha256 $file
    if ($got -ne $want) { Fail ('hash mismatch for ' + $Matches[2] + ': listed ' + $want + ', file ' + $got) }
    $n++
  }
  if ($n -lt 2) { Fail 'SHA256SUMS lists fewer than two files' }
  Write-Host ('release-assets: OK, ' + $n + ' files match SHA256SUMS')
  exit 0
}
Fail 'give -Write or -Verify'
