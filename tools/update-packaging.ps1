# tools/update-packaging.ps1 - writes the winget and Scoop manifests in packaging/ for one published release.
#   update-packaging.ps1 -Version 0.5.0 -Sums <folder with SHA256SUMS-slim> [-ReleaseDate 2026-12-22] [-MinimumOS 10.0.19041.0]
# Both use the Slim edition: winget installs the .NET Desktop Runtime 10 as a dependency, Scoop suggests it.
# Nothing is submitted anywhere. Windows PowerShell 5.1 and Constrained Language Mode safe.
param([Parameter(Mandatory = $true)][string]$Version, [Parameter(Mandatory = $true)][string]$Sums, [string]$ReleaseDate = '', [string]$MinimumOS = '10.0.19041.0')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
function Fail([string]$msg) { Write-Host ('update-packaging: FAIL - ' + $msg) -ForegroundColor Red; exit 1 }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { Fail ('not a version x.y.z: ' + $Version) }
if ($MinimumOS -notmatch '^10\.0\.\d+\.\d+$') { Fail ('not a Windows version: ' + $MinimumOS) }
if (-not $ReleaseDate) { $ReleaseDate = Get-Date -Format 'yyyy-MM-dd' }
if ($ReleaseDate -notmatch '^\d{4}-\d\d-\d\d$') { Fail ('not a date yyyy-mm-dd: ' + $ReleaseDate) }

$list = @(Get-Content -LiteralPath (Join-Path $Sums 'SHA256SUMS-slim'))
function Get-Sum([string]$name) {
  foreach ($l in $list) { if ($l -match '^([0-9a-f]{64})  (\S+)\s*$' -and $Matches[2] -eq $name) { return $Matches[1] } }
  return ''
}
$setup = 'ReTasked-' + $Version + '-slim-setup-x64.exe'
$zip = 'ReTasked-' + $Version + '-slim-portable-x64.zip'
$setupSum = Get-Sum $setup
$zipSum = Get-Sum $zip
if (-not $setupSum) { Fail ('no checksum for ' + $setup) }
if (-not $zipSum) { Fail ('no checksum for ' + $zip) }

$repo = 'https://github.com/golab5234/ReTasked'
$files = $repo + '/releases/download/v' + $Version + '/'
$id = 'golab5234.ReTasked'
$schema = '1.12.0'

$winget = Join-Path $root 'packaging/winget'
$scoop = Join-Path $root 'packaging/scoop'
foreach ($d in @($winget, $scoop)) { if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Path $d | Out-Null } }

$text = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema
"@
Set-Content -LiteralPath (Join-Path $winget ($id + '.yaml')) -Value $text -Encoding ASCII

$text = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
Platform:
- Windows.Desktop
MinimumOSVersion: $MinimumOS
InstallerType: nullsoft
Scope: user
InstallModes:
- interactive
- silent
UpgradeBehavior: install
FileExtensions:
- retask
ProductCode: ReTasked
ReleaseDate: $ReleaseDate
Dependencies:
  PackageDependencies:
  - PackageIdentifier: Microsoft.DotNet.DesktopRuntime.10
Installers:
- Architecture: x64
  InstallerUrl: $files$setup
  InstallerSha256: $($setupSum.ToUpper())
ManifestType: installer
ManifestVersion: $schema
"@
Set-Content -LiteralPath (Join-Path $winget ($id + '.installer.yaml')) -Value $text -Encoding ASCII

$text = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: ReTasked contributors
PublisherUrl: https://github.com/golab5234
PublisherSupportUrl: $repo/issues
PrivacyUrl: $repo/blob/main/PRIVACY.md
PackageName: ReTasked
PackageUrl: $repo
License: MIT
LicenseUrl: $repo/blob/main/LICENSE
Copyright: Copyright (c) 2026 ReTasked contributors
ShortDescription: Mouse and keyboard macro recorder with an editor, colour waits and an auto clicker.
Description: Records mouse and keyboard input and plays it back. Every click, key and delay can be edited without a new recording. Macros can wait for a pixel colour, type text, follow a window and start with their own shortcut. Opens TinyTask .rec files. No account, no telemetry.
Moniker: retasked
Tags:
- auto-clicker
- automation
- keyboard
- macro
- macro-recorder
- mouse
- tinytask
ReleaseNotesUrl: $repo/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: $schema
"@
Set-Content -LiteralPath (Join-Path $winget ($id + '.locale.en-US.yaml')) -Value $text -Encoding ASCII

$text = @"
{
    "version": "$Version",
    "description": "Mouse and keyboard macro recorder with an editor, colour waits and an auto clicker.",
    "homepage": "$repo",
    "license": "MIT",
    "notes": "ReTasked needs the .NET Desktop Runtime 10. Close ReTasked before an update.",
    "suggest": {
        ".NET Desktop Runtime 10": "versions/windowsdesktop-runtime-10.0"
    },
    "architecture": {
        "64bit": {
            "url": "$files$zip",
            "hash": "$zipSum"
        }
    },
    "shortcuts": [
        [
            "ReTasked.exe",
            "ReTasked"
        ]
    ],
    "checkver": "github",
    "autoupdate": {
        "architecture": {
            "64bit": {
                "url": "$repo/releases/download/v`$version/ReTasked-`$version-slim-portable-x64.zip",
                "hash": {
                    "url": "$repo/releases/download/v`$version/SHA256SUMS-slim"
                }
            }
        }
    }
}
"@
Set-Content -LiteralPath (Join-Path $scoop 'retasked.json') -Value $text -Encoding ASCII
Write-Host ('update-packaging: manifests for ' + $Version + ' written to packaging/')
exit 0
