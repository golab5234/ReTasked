# tools/pe-inventory.ps1 - static inventory of PE files (.exe/.dll) for Smart App Control (Smart App Control checks EVERY loaded PE).
#   pe-inventory.ps1 -Path <folder or file> [-Path ...] [-AllowList installer/pe-allowlist.txt] [-Report <file>]
# Every PE file is either Microsoft-signed with status Valid, or its file name matches an entry of the allow-list ("pattern | reason", -like wildcards).
# After a SignPath signature the entries for our own files are removed and the script requires publisher "SignPath Foundation" with -RequireSigned.
# Exit 0 = no PE file outside the allow-list. Windows PowerShell 5.1 and Constrained Language Mode safe.
param([Parameter(Mandatory = $true)][string[]]$Path, [string]$AllowList = '', [string]$Report = '', [switch]$RequireSigned)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $AllowList) { $AllowList = Join-Path $root 'installer/pe-allowlist.txt' }
$allow = @()
foreach ($l in (Get-Content -LiteralPath $AllowList)) {
  if ($l -match '^\s*#' -or $l -notmatch '\|') { continue }
  $parts = $l -split '\|', 2
  $pattern = $parts[0].Trim()
  $reason = $parts[1].Trim()
  if (-not $pattern -or -not $reason) { Write-Host ('pe-inventory: allow-list entry without a reason: ' + $l) -ForegroundColor Red; exit 1 }
  $allow += @{ Pattern = $pattern; Reason = $reason; Used = $false }
}
$pe = @()
foreach ($p in $Path) {
  if (Test-Path -LiteralPath $p -PathType Container) { $pe += @(Get-ChildItem -LiteralPath $p -Recurse -File | Where-Object { $_.Extension -match '^\.(exe|dll|sys|ocx|node|scr|cpl)$' }) }
  else { $pe += @(Get-Item -LiteralPath $p) }
}
$rows = @()
$bad = @()
foreach ($f in $pe) {
  $sig = Get-AuthenticodeSignature -LiteralPath $f.FullName
  $subject = ''
  if ($sig.SignerCertificate) { $subject = $sig.SignerCertificate.Subject }
  $class = 'unsigned'
  if ($sig.Status -eq 'Valid' -and $subject -match 'O=Microsoft Corporation') { $class = 'microsoft' }
  elseif ($sig.Status -eq 'Valid' -and $subject -match 'SignPath Foundation') { $class = 'signpath' }
  elseif ($sig.Status -eq 'Valid') { $class = 'other-signed' }
  $reason = ''
  if ($class -eq 'unsigned' -or $class -eq 'other-signed') {
    foreach ($a in $allow) { if ($f.Name -like $a.Pattern) { $a.Used = $true; $reason = $a.Reason; break } }
    if (-not $reason) { $bad += $f.FullName }
  }
  if ($RequireSigned -and $class -ne 'microsoft' -and $class -ne 'signpath') { $bad += $f.FullName }
  $rows += ($f.Name + ' | ' + $class + ' | ' + $sig.Status + ' | ' + $reason)
}
if ($Report) { Set-Content -LiteralPath $Report -Value $rows -Encoding UTF8 }
$n = @($rows).Count
Write-Host ('pe-inventory: ' + $n + ' PE files, microsoft-signed ' + @($rows | Where-Object { $_ -match '\| microsoft \|' }).Count + ', allow-listed ' + @($rows | Where-Object { $_ -match '\| (unsigned|other-signed) \| [^|]*\| \S' }).Count)
if ($n -eq 0) { Write-Host 'pe-inventory: FAIL - no PE file found under the given path' -ForegroundColor Red; exit 1 }
if ($bad.Count -gt 0) {
  Write-Host 'pe-inventory: FAIL - PE files outside the allow-list (unsigned or not Microsoft-signed):' -ForegroundColor Red
  foreach ($b in $bad) { Write-Host ('  ' + $b) -ForegroundColor Red }
  exit 1
}
exit 0
