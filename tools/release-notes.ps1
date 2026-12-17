# tools/release-notes.ps1 -Version 0.1.0 -Out <file> [-Signed]
# Writes the release notes: the CHANGELOG.md section of that version, then the signature status line. Fails when the section is missing or empty.
# Windows PowerShell 5.1 and Constrained Language Mode safe.
param([Parameter(Mandatory = $true)][string]$Version, [Parameter(Mandatory = $true)][string]$Out, [switch]$Signed)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
function Fail([string]$msg) { Write-Host ('release-notes: FAIL - ' + $msg) -ForegroundColor Red; exit 1 }
$lines = @(Get-Content -LiteralPath (Join-Path $root 'CHANGELOG.md'))
$body = @()
$inside = $false
foreach ($l in $lines) {
  if ($l -match '^## \[([^\]]+)\]') {
    if ($inside) { break }
    if ($Matches[1] -eq $Version) { $inside = $true; continue }
  }
  elseif ($inside) { $body += $l }
}
if (-not $inside) { Fail ('CHANGELOG.md has no section "## [' + $Version + ']"') }
$text = (($body -join "`n").Trim())
if (-not $text) { Fail ('the CHANGELOG.md section of ' + $Version + ' is empty') }
$notes = @($text, '', '---')
if ($Signed) {
  $notes += 'Signature: signed. Free code signing provided by SignPath.io, certificate by SignPath Foundation.'
} else {
  $notes += 'Signature: UNSIGNED. This release has no code signature yet (see CODE_SIGNING.md). Windows SmartScreen may warn, and Smart App Control can block it: read "Windows warnings and Smart App Control" in the README. Check the download with SHA256SUMS and `gh attestation verify`.'
}
Set-Content -LiteralPath $Out -Value $notes -Encoding UTF8
Write-Host ('release-notes: wrote ' + $Out)
exit 0
