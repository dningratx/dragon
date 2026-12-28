param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$InstallerPath = "",
    [string]$ReleaseDate = (Get-Date).ToString("yyyy-MM-dd")
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($InstallerPath)) {
    $InstallerPath = Join-Path $RepoRoot "dist\DraGon-Setup.exe"
}

if (-not (Test-Path $InstallerPath)) {
    Write-Error "Berkas installer tidak ditemukan: $InstallerPath"
    exit 1
}

$sha256 = (Get-FileHash -Path $InstallerPath -Algorithm SHA256).Hash.ToUpperInvariant()
$outDir = Join-Path $RepoRoot "packaging\winget\dningratx.DraGon\$Version"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

$versionYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.9.0.schema.json

PackageIdentifier: dningratx.DraGon
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.9.0
"@

$installerYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.9.0.schema.json

PackageIdentifier: dningratx.DraGon
PackageVersion: $Version
InstallerLocale: en-US
MinimumOSVersion: 10.0.19041.0
InstallerType: exe
Scope: user
InstallModes:
  - interactive
UpgradeBehavior: install
ReleaseDate: $ReleaseDate
Installers:
  - Architecture: x64
    InstallerUrl: https://github.com/dningratx/dragon/releases/download/v$Version/DraGon-Setup.exe
    InstallerSha256: $sha256
ManifestType: installer
ManifestVersion: 1.9.0
"@

$enLocaleYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.1.9.0.schema.json

PackageIdentifier: dningratx.DraGon
PackageVersion: $Version
PackageLocale: en-US
Publisher: dningratx
PublisherUrl: https://github.com/dningratx/dragon
PublisherSupportUrl: https://github.com/dningratx/dragon/issues
Author: dningratx
PackageName: DraGon
PackageUrl: https://github.com/dningratx/dragon
License: MIT
LicenseUrl: https://github.com/dningratx/dragon
ShortDescription: Lightweight Windows local web development control panel for PHP, Laravel, Node.js, Apache, Nginx, and MariaDB.
Description: >-
  DraGon is a lightweight Windows local web development control panel with automatic .dra local domains,
  local HTTPS certificates, multi-version PHP and database management, and one-click Cloudflare Tunnel sharing.
Moniker: dragon
Tags:
  - apache
  - development
  - laravel
  - localhost
  - mariadb
  - nginx
  - nodejs
  - php
  - web-server
ReleaseNotesUrl: https://github.com/dningratx/dragon/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: 1.9.0
"@

$idLocaleYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.locale.1.9.0.schema.json

PackageIdentifier: dningratx.DraGon
PackageVersion: $Version
PackageLocale: id-ID
Publisher: dningratx
PublisherUrl: https://github.com/dningratx/dragon
PublisherSupportUrl: https://github.com/dningratx/dragon/issues
PackageName: DraGon
PackageUrl: https://github.com/dningratx/dragon
ShortDescription: Panel kontrol development web lokal Windows yang ringan untuk PHP, Laravel, Node.js, Apache, Nginx, dan MariaDB.
Description: >-
  DraGon adalah aplikasi desktop Windows untuk lingkungan development web lokal dengan domain .dra otomatis,
  sertifikat HTTPS lokal, pengelola multi-versi PHP dan database, serta berbagi proyek ke internet via Cloudflare Tunnel.
ReleaseNotesUrl: https://github.com/dningratx/dragon/releases/tag/v$Version
ManifestType: locale
ManifestVersion: 1.9.0
"@

[System.IO.File]::WriteAllText((Join-Path $outDir "dningratx.DraGon.yaml"), $versionYaml, $utf8NoBom)
[System.IO.File]::WriteAllText((Join-Path $outDir "dningratx.DraGon.installer.yaml"), $installerYaml, $utf8NoBom)
[System.IO.File]::WriteAllText((Join-Path $outDir "dningratx.DraGon.locale.en-US.yaml"), $enLocaleYaml, $utf8NoBom)
[System.IO.File]::WriteAllText((Join-Path $outDir "dningratx.DraGon.locale.id-ID.yaml"), $idLocaleYaml, $utf8NoBom)

Write-Host "Manifest WinGet berhasil dibuat di: $outDir" -ForegroundColor Green
Write-Host "SHA-256: $sha256" -ForegroundColor Cyan
