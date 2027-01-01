<#
.SYNOPSIS
Writes the winget manifest of a published Lumenox version. The checksum comes from GitHub, nothing is downloaded.
.EXAMPLE
.\packaging\winget\New-Manifest.ps1 -Version 2.9.0 -Output .\artifacts\winget
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string]$Output
)

$ErrorActionPreference = 'Stop'
$id = 'Mustafa852.Lumenox'
$repository = 'https://github.com/Mustafa852/Lumenox'
$schema = '1.10.0'

$headers = if ($env:GITHUB_TOKEN) { @{ Authorization = "Bearer $env:GITHUB_TOKEN" } } else { @{} }
$release = Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/Mustafa852/Lumenox/releases/tags/v$Version"
if ($release.draft -or $release.prerelease) { throw "v$Version is not a full release." }
$setup = @($release.assets | Where-Object { $_.name -eq 'Lumenox-Setup-win-x64.exe' })
if ($setup.Count -ne 1 -or $setup[0].digest -notmatch '^sha256:([0-9a-f]{64})$') { throw "v$Version has no installer with a SHA-256 value." }
$hash = $Matches[1].ToUpperInvariant()
$date = ([DateTime]$release.published_at).ToUniversalTime().ToString('yyyy-MM-dd')

$folder = Join-Path $Output "manifests\m\Mustafa852\Lumenox\$Version"
New-Item -ItemType Directory -Force -Path $folder | Out-Null

function Save([string]$name, [string]$type, [string]$body) {
    $text = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$type.$schema.schema.json`n`n" +
        "PackageIdentifier: $id`nPackageVersion: $Version`n" + $body.Replace("`r", '').Trim() + "`nManifestType: $type`nManifestVersion: $schema`n"
    # Without a byte order mark, as the community repository wants it.
    [IO.File]::WriteAllText((Join-Path (Resolve-Path $folder) $name), $text, [Text.UTF8Encoding]::new($false))
}

Save "$id.yaml" 'version' 'DefaultLocale: en-US'

Save "$id.installer.yaml" 'installer' @"
Platform:
- Windows.Desktop
MinimumOSVersion: 10.0.17763.0
InstallerType: inno
Scope: user
InstallModes:
- interactive
- silent
- silentWithProgress
UpgradeBehavior: install
ReleaseDate: $date
AppsAndFeaturesEntries:
- ProductCode: '{FCBBCE4C-BC92-4858-AE16-E6C0F7913425}_is1'
ProductCode: '{FCBBCE4C-BC92-4858-AE16-E6C0F7913425}_is1'
Installers:
- Architecture: x64
  InstallerUrl: $repository/releases/download/v$Version/Lumenox-Setup-win-x64.exe
  InstallerSha256: $hash
"@

Save "$id.locale.en-US.yaml" 'defaultLocale' @"
PackageLocale: en-US
Publisher: Mustafa852
PublisherUrl: https://github.com/Mustafa852
PublisherSupportUrl: $repository/issues
PrivacyUrl: $repository/blob/main/PRIVACY.md
PackageName: Lumenox
PackageUrl: $repository
License: MIT
LicenseUrl: $repository/blob/main/LICENSE
ShortDescription: Windows control center where every setting can be undone.
Description: |-
  Live hardware figures, driver and program updates, a cleaner that shows what it deletes, network checks, repairs,
  display controls and reversible Windows settings in one window. Turkish and English.
Tags:
- cleaner
- hardware-monitor
- network
- repair
- tweaks
- windows
ReleaseNotesUrl: $repository/releases/tag/v$Version
"@

Save "$id.locale.tr-TR.yaml" 'locale' @"
PackageLocale: tr-TR
Publisher: Mustafa852
PackageName: Lumenox
License: MIT
ShortDescription: Her ayarı geri alınabilen Windows kontrol merkezi.
Description: |-
  Canlı donanım değerleri, sürücü ve program güncellemeleri, ne sildiğini gösteren temizlik, ağ kontrolü, onarım araçları,
  ekran ayarları ve geri alınabilir Windows ayarları tek pencerede. Türkçe ve İngilizce.
"@

$folder
