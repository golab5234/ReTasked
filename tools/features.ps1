# tools/features.ps1 - the ONLY writer of docs/features.json (never edit the file by hand).
# One entry per line. The text of a promise never changes: tools/check-features.ps1 compares the file with origin/main (or HEAD before the first push).
#   features.ps1 next                              -> the first 5 features that are not passing yet (with the accept sentence)
#   features.ps1 show <id>                         -> one entry
#   features.ps1 set <id> true|false [evidence]    -> change passes, verifiedAt, evidence (auto: the test must really pass; check-features.ps1 enforces it)
#   features.ps1 test <id> <prefix>                -> set the test prefix ONCE (only while it is empty), for example M1_003
#   features.ps1 accept <id> <WHEN ... THEN ...>   -> set the acceptance sentence ONCE (only while it is empty)
#   features.ps1 add <id> <kind> <source> <promise> -> append a NEW feature (kind auto or manual; id like M2-011); existing entries are never edited
# Texts are ASCII, without double quotes, backslashes and dollar signs. Windows PowerShell 5.1 and Constrained Language Mode safe.
param([Parameter(Position = 0)][string]$Cmd = 'next', [Parameter(Position = 1)][string]$Id = '', [Parameter(Position = 2)][string]$Val = '', [Parameter(Position = 3)][string]$Evidence = '', [Parameter(Position = 4)][string]$Promise = '')
$root = Split-Path -Parent $PSScriptRoot
$fp = Join-Path $root 'docs/features.json'
$lines = @(Get-Content -LiteralPath $fp)
function Bad-Text([string]$t) { return ($t -match '["\\$\r\n]') -or ($t -match '[^\x20-\x7E]') }
function Find-Line([string]$id) {
  $hits = @()
  for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i] -match ('^\{"id"\s*:\s*"' + $id + '"')) { $hits += $i } }
  return $hits
}
if ($Cmd -eq 'next') {
  $n = 0
  foreach ($l in $lines) {
    if ($l -match '"passes"\s*:\s*false') {
      $x = $l.Trim().TrimEnd(',') | ConvertFrom-Json
      Write-Host ($x.id + '  [' + $x.kind + ']  ' + $x.promise)
      if ($x.accept) { Write-Host ('      accept: ' + $x.accept) }
      $n++
      if ($n -ge 5) { break }
    }
  }
  if ($n -eq 0) { Write-Host 'all features pass' }
  exit 0
}
if ($Cmd -eq 'show' -and $Id) {
  foreach ($l in $lines) { if ($l -match ('"id"\s*:\s*"' + $Id + '"')) { Write-Host $l.Trim() } }
  exit 0
}
if ($Cmd -eq 'set' -and $Id -and ($Val -eq 'true' -or $Val -eq 'false')) {
  if (Bad-Text $Evidence) { Write-Host 'evidence must be ASCII without quotes, backslashes, dollar signs or newlines (use / in paths)' -ForegroundColor Red; exit 1 }
  $hits = @(Find-Line $Id)
  if ($hits.Count -ne 1) { Write-Host ('features.ps1: id not found or ambiguous: ' + $Id) -ForegroundColor Red; exit 1 }
  $l = $lines[$hits[0]]
  $l = $l -replace '"passes"\s*:\s*(true|false)', ('"passes":' + $Val)
  $l = $l -replace '"verifiedAt"\s*:\s*"[^"]*"', ('"verifiedAt":"' + (Get-Date -Format 'yyyy-MM-dd') + '"')
  if ($Evidence) { $l = $l -replace '"evidence"\s*:\s*"[^"]*"', ('"evidence":"' + $Evidence + '"') }
  $lines[$hits[0]] = $l
  Set-Content -LiteralPath $fp -Value $lines -Encoding ascii
  Write-Host ('features.ps1: ' + $Id + ' passes=' + $Val + ' (now run tools/check-features.ps1)')
  exit 0
}
if (($Cmd -eq 'test' -or $Cmd -eq 'accept') -and $Id -and $Val) {
  if (Bad-Text $Val) { Write-Host 'text must be ASCII without quotes, backslashes, dollar signs or newlines' -ForegroundColor Red; exit 1 }
  if ($Cmd -eq 'accept' -and $Val -notmatch '^WHEN .+ THEN .+') { Write-Host 'accept must have the form: WHEN ... THEN ...' -ForegroundColor Red; exit 1 }
  if ($Cmd -eq 'test' -and $Val -notmatch '^M\d+_\d{3}$') { Write-Host 'test prefix must look like M1_003' -ForegroundColor Red; exit 1 }
  $hits = @(Find-Line $Id)
  if ($hits.Count -ne 1) { Write-Host ('features.ps1: id not found or ambiguous: ' + $Id) -ForegroundColor Red; exit 1 }
  $l = $lines[$hits[0]]
  $pat = '"' + $Cmd + '"\s*:\s*""'
  if ($l -notmatch $pat) { Write-Host ('features.ps1: ' + $Cmd + ' of ' + $Id + ' is already set and never changes') -ForegroundColor Red; exit 1 }
  $lines[$hits[0]] = $l -replace $pat, ('"' + $Cmd + '":"' + $Val + '"')
  Set-Content -LiteralPath $fp -Value $lines -Encoding ascii
  Write-Host ('features.ps1: ' + $Cmd + ' of ' + $Id + ' set')
  exit 0
}
if ($Cmd -eq 'add' -and $Id -and ($Val -eq 'auto' -or $Val -eq 'manual') -and $Evidence -and $Promise) {
  if ($Id -notmatch '^M\d+-\d{3}$') { Write-Host 'id must look like M2-011' -ForegroundColor Red; exit 1 }
  if ((Bad-Text $Evidence) -or (Bad-Text $Promise)) { Write-Host 'source and promise must be ASCII without quotes, backslashes, dollar signs or newlines' -ForegroundColor Red; exit 1 }
  if (@(Find-Line $Id).Count -gt 0) { Write-Host ('features.ps1: id already exists: ' + $Id) -ForegroundColor Red; exit 1 }
  $last = -1
  for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].StartsWith('{')) { $last = $i } }
  if ($last -lt 0) { Write-Host 'features.ps1: no entries found' -ForegroundColor Red; exit 1 }
  $new = '{"id":"' + $Id + '","source":"' + $Evidence + '","promise":"' + $Promise + '","kind":"' + $Val + '","test":"","accept":"","passes":false,"verifiedAt":"","evidence":""}'
  $out = @()
  for ($i = 0; $i -lt $lines.Count; $i++) {
    $l = $lines[$i]
    if ($i -eq $last -and -not $l.EndsWith(',')) { $l = $l + ',' }
    if ($i -eq $lines.Count - 1 -and $lines[$i].Trim() -eq ']') { $out += $new }
    $out += $l
  }
  Set-Content -LiteralPath $fp -Value $out -Encoding ascii
  Write-Host ('features.ps1: added ' + $Id + ' (now set its accept sentence with: features.ps1 accept ' + $Id + ' text)')
  exit 0
}
Write-Host 'usage: features.ps1 next | show <id> | set <id> true|false [evidence] | test <id> <prefix> | accept <id> <WHEN ... THEN ...> | add <id> auto|manual <source> <promise>'
exit 1
