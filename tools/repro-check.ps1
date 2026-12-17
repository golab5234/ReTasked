# tools/repro-check.ps1 - reproducibility: publishes the program twice from a clean obj folder and compares the hashes of our own files.
# The file metadata and the hashes must not depend on the build run (SignPath: the product version is identical in every build of a version).
# Exit 0 = identical. Windows PowerShell 5.1 and Constrained Language Mode safe.
$ErrorActionPreference = 'Stop'
# SHA-256 through certutil: Get-FileHash fails in Constrained Language Mode on this Windows PowerShell (its module creates a .NET hasher).
function Get-Sha256([string]$path) {
  $o = @(& certutil -hashfile $path SHA256)
  if ($LASTEXITCODE -ne 0 -or $o.Count -lt 2) { return '' }
  return (($o[1] -replace '\s', '').ToLower())
}
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
$names = @('ReTasked.exe', 'ReTasked.dll', 'ReTasked.Core.dll', 'ReTasked.Platform.dll')
$sums = @{}
foreach ($run in @('a', 'b')) {
  $out = Join-Path $root ('artifacts/repro-' + $run)
  if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
  foreach ($p in @('ReTasked', 'ReTasked.Core', 'ReTasked.Platform', 'ReTasked.InputHelper')) {
    $o = Join-Path $root ('src/' + $p + '/obj/Release')
    if (Test-Path -LiteralPath $o) { Remove-Item -LiteralPath $o -Recurse -Force }
  }
  & dotnet publish (Join-Path $root 'src/ReTasked/ReTasked.csproj') -c Release -o $out --nologo -v q
  if ($LASTEXITCODE -ne 0) { Write-Host 'repro-check: FAIL - publish failed' -ForegroundColor Red; exit 1 }
  foreach ($n in $names) { $sums[$run + '/' + $n] = Get-Sha256 (Join-Path $out $n) }
}
$bad = @()
foreach ($n in $names) { if ($sums['a/' + $n].Length -ne 64 -or $sums['a/' + $n] -ne $sums['b/' + $n]) { $bad += $n } }
if ($bad.Count -gt 0) { Write-Host ('repro-check: FAIL - not reproducible: ' + ($bad -join ', ')) -ForegroundColor Red; exit 1 }
Write-Host ('repro-check: OK, ' + $names.Count + ' files identical in two clean builds')
exit 0
