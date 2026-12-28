param(
    [Parameter(Mandatory = $true)]
    [string[]]$Files,
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [string]$CertificatePath = $env:DRAGON_SIGN_PFX_PATH,
    [string]$CertificatePassword = $env:DRAGON_SIGN_PFX_PASSWORD,
    [string]$CertificateThumbprint = $env:DRAGON_SIGN_CERT_THUMBPRINT,
    [switch]$Required
)

$ErrorActionPreference = "Stop"

function Find-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $sdkRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    if (Test-Path $sdkRoot) {
        $found = Get-ChildItem -Path $sdkRoot -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($found) { return $found.FullName }
    }

    return $null
}

$hasPfx = -not [string]::IsNullOrWhiteSpace($CertificatePath) -and (Test-Path $CertificatePath)
$hasThumbprint = -not [string]::IsNullOrWhiteSpace($CertificateThumbprint)

if (-not $hasPfx -and -not $hasThumbprint) {
    $msg = "Code signing dilewati: tidak ada DRAGON_SIGN_PFX_PATH atau DRAGON_SIGN_CERT_THUMBPRINT yang dikonfigurasi."
    if ($Required) {
        Write-Error $msg
        exit 1
    }
    Write-Host "[Sign] $msg" -ForegroundColor DarkGray
    exit 0
}

$signTool = Find-SignTool
if (-not $signTool) {
    $msg = "signtool.exe tidak ditemukan. Pasang Windows 10/11 SDK (Signing Tools) untuk menandatangani binary."
    if ($Required) {
        Write-Error $msg
        exit 1
    }
    Write-Warning "[Sign] $msg"
    exit 0
}

foreach ($file in $Files) {
    if (-not (Test-Path $file)) {
        Write-Warning "[Sign] Berkas tidak ditemukan: $file"
        continue
    }

    Write-Host "[Sign] Menandatangani: $file" -ForegroundColor Cyan
    $args = @("sign", "/fd", "SHA256", "/tr", $TimestampUrl, "/td", "SHA256")
    if ($hasPfx) {
        $args += @("/f", $CertificatePath)
        if (-not [string]::IsNullOrWhiteSpace($CertificatePassword)) {
            $args += @("/p", $CertificatePassword)
        }
    } else {
        $args += @("/sha1", $CertificateThumbprint, "/sm")
    }
    $args += $file

    & $signTool @args
    if ($LASTEXITCODE -ne 0) {
        Write-Error "[Sign] Gagal menandatangani $file (exit code $LASTEXITCODE)."
        exit $LASTEXITCODE
    }
}

Write-Host "[Sign] Semua berkas berhasil ditandatangani." -ForegroundColor Green
