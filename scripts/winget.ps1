<#
.SYNOPSIS
Writes the three winget manifests for a release and zips them as winget-manifests.zip.
.PARAMETER Version
Release version, x.y.z.
.PARAMETER InstallerUrl
Download URL of the setup exe.
.PARAMETER Sha256
SHA-256 of the setup exe (hex).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$InstallerUrl,
    [Parameter(Mandatory)][string]$Sha256
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$id = 'AkshitBansal.Flick'
$repo = 'https://github.com/akshit-bansal11/flick'
$schema = 'https://aka.ms/winget-manifest'
$dir = Join-Path $PWD "winget/$Version"
New-Item -ItemType Directory -Force $dir | Out-Null

function Write-Manifest($Name, $Type, $Body) {
    $text = "# yaml-language-server: `$schema=$schema.$Type.1.9.0.schema.json`n" +
        "PackageIdentifier: $id`nPackageVersion: $Version`n$Body" +
        "ManifestType: $Type`nManifestVersion: 1.9.0`n"
    [System.IO.File]::WriteAllText((Join-Path $dir "$id.$Name"), $text.Replace("`r`n", "`n"), [System.Text.UTF8Encoding]::new($false))
}

Write-Manifest 'yaml' 'version' "DefaultLocale: en-US`n"
Write-Manifest 'installer.yaml' 'installer' @"
InstallerType: nullsoft
Scope: user
Installers:
  - Architecture: x64
    InstallerUrl: $InstallerUrl
    InstallerSha256: $($Sha256.ToUpperInvariant())

"@
Write-Manifest 'locale.en-US.yaml' 'defaultLocale' @"
PackageLocale: en-US
Publisher: Akshit Bansal
PackageName: Flick
PackageUrl: $repo
License: MIT
LicenseUrl: $repo/blob/main/LICENSE
ShortDescription: Free, open-source, keyboard-first launcher for Windows.

"@

Compress-Archive -Path "$dir/*" -DestinationPath (Join-Path $PWD 'winget-manifests.zip') -Force
