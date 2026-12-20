# tools/publish-helper.ps1 <output folder> - publishes the elevated input helper as ONE exe (no side DLLs).
# The release copies that single file next to ReTasked.exe instead of the loose build output (ReTasked.InputHelper.dll, .deps.json).
param([Parameter(Mandatory = $true)][string]$Out, [switch]$Slim)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publishArgs = @()
if ($Slim) { $publishArgs = @('--no-restore', ('-p:DirectoryBuildTargetsPath=' + (Join-Path $PSScriptRoot 'slim.targets'))) }
& dotnet publish (Join-Path $root 'src/ReTasked.InputHelper/ReTasked.InputHelper.csproj') -c Release -o $Out --nologo -v q @publishArgs
if ($LASTEXITCODE -ne 0) { Write-Host 'publish-helper: dotnet publish failed' -ForegroundColor Red; exit 1 }
Get-ChildItem -LiteralPath $Out -Filter *.pdb -File | Remove-Item -Force   # symbols of the referenced projects are not shipped
$files = @(Get-ChildItem -LiteralPath $Out -File)
if ($files.Count -ne 1 -or $files[0].Name -ne 'ReTasked.InputHelper.exe') { Write-Host ('publish-helper: expected exactly ReTasked.InputHelper.exe, found ' + (($files | ForEach-Object { $_.Name }) -join ', ')) -ForegroundColor Red; exit 1 }
Write-Host ('publish-helper: OK ' + $files[0].FullName + ' (' + [int]($files[0].Length / 1MB) + ' MB)')
exit 0
