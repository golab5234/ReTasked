# tools/licence-check.ps1 - licence gate for what ships. Every NuGet package that a shipped project (src/**) locks must be named in
# THIRD-PARTY-NOTICES.md (with its licence); build-only tooling packages are listed here with the reason. Projects, tests and tools/ are not shipped.
# Exit 0 = pass. Windows PowerShell 5.1 and Constrained Language Mode safe.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$buildOnly = @('microsoft.net.illink.tasks')   # MSBuild task that only runs at publish time; nothing of it ships
$notices = Get-Content -LiteralPath (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Raw
$bad = @()
$seen = @()
foreach ($f in @(Get-ChildItem -Path (Join-Path $root 'src') -Filter packages.lock.json -Recurse -File | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' })) {
  $json = Get-Content -LiteralPath $f.FullName -Raw | ConvertFrom-Json
  foreach ($fw in $json.dependencies.PSObject.Properties) {
    foreach ($pkg in $fw.Value.PSObject.Properties) {
      if ($pkg.Value.type -eq 'Project') { continue }
      $id = $pkg.Name
      if ($buildOnly -contains $id.ToLower()) { continue }
      $seen += $id
      if ($notices -notlike ('*' + $id + '*')) { $bad += ($id + ' (' + $f.Directory.Name + ')') }
    }
  }
}
if ($bad.Count -gt 0) {
  Write-Host 'licence-check: FAIL - shipped packages missing from THIRD-PARTY-NOTICES.md:' -ForegroundColor Red
  foreach ($b in $bad) { Write-Host ('  ' + $b) -ForegroundColor Red }
  exit 1
}
Write-Host ('licence-check: OK, ' + @($seen | Sort-Object -Unique).Count + ' shipped third-party packages, all in THIRD-PARTY-NOTICES.md')
exit 0
