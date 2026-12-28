# Panduan Code Signing & Kepercayaan Windows (DraGon)

Dokumen ini menjelaskan cara menandatangani binary DraGon (`DraGon.App.exe`, `DraGon.Elevator.exe`, dan `DraGon-Setup.exe`) serta mendaftarkannya ke kanal distribusi resmi agar tidak diblokir Windows Defender SmartScreen di komputer lain.

## 1. Code Signing Otomatis di GitHub Actions

Workflow `.github/workflows/release.yml` berjalan otomatis saat tag `v*` di-push (atau secara manual lewat tab **Actions**).

### Opsi A: Microsoft Azure Trusted Signing (Direkomendasikan)
Tambahkan *Repository Secrets* berikut di GitHub (**Settings -> Secrets and variables -> Actions**):
- `AZURE_TENANT_ID`
- `AZURE_CLIENT_ID`
- `AZURE_CLIENT_SECRET`
- `AZURE_SIGNING_ENDPOINT` (contoh: `https://eus.codesigning.azure.net/`)
- `AZURE_SIGNING_ACCOUNT`
- `AZURE_SIGNING_CERT_PROFILE`

Jika secret tersebut terisi, workflow otomatis menandatangani `DraGon-Setup.exe` menggunakan `azure/trusted-signing-action`.

### Opsi B: Sertifikat PFX (OV / EV Code Signing)
Tambahkan *Repository Secrets* berikut di GitHub:
- `DRAGON_SIGN_PFX_BASE64`: isi file `.pfx` dalam format Base64 (`[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))`)
- `DRAGON_SIGN_PFX_PASSWORD`: kata sandi file `.pfx`

### Opsi C: SignPath.io (Gratis untuk Open-Source)
Jika repositori ini tetap publik dengan lisensi open-source standar:
1. Daftar program open-source gratis di https://signpath.io/product/open-source.
2. Hubungkan repositori `dningratx/dragon` dan gunakan artifact dari `.github/workflows/release.yml` sebagai input penandatanganan.

### Penandatanganan Lokal
Di komputer lokal (Windows SDK `signtool.exe` terpasang), set environment variable berikut sebelum menjalankan `scripts\build-installer.ps1`:

```powershell
$env:DRAGON_SIGN_PFX_PATH = "C:\path\to\cert.pfx"
$env:DRAGON_SIGN_PFX_PASSWORD = "password-anda"
powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1 -Mode Online -SignRequired
```

## 2. Submit ke Microsoft Security Intelligence (Gratis)

Setiap kali merilis versi baru, kirimkan `DraGon-Setup.exe` ke portal resmi Microsoft untuk mengurangi deteksi *false positive* Windows Defender:
- https://www.microsoft.com/en-us/wdsi/filesubmission
- Pilih **Software developer** lalu unggah `DraGon-Setup.exe`.

## 3. Distribusi Lewat WinGet (`winget install dningratx.DraGon`)

Manifest WinGet tersimpan di `packaging/winget/dningratx.DraGon/<versi>/` dan dapat dibuat ulang untuk versi baru dengan:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\generate-winget-manifest.ps1 -Version "1.3.7"
```

Cara mengajukan ke repositori resmi WinGet:
1. Validasi manifest secara lokal:
   ```powershell
   winget validate --manifest packaging\winget\dningratx.DraGon\1.3.7
   ```
2. Fork `https://github.com/microsoft/winget-pkgs`.
3. Salin folder `packaging\winget\dningratx.DraGon\1.3.7\` ke `manifests/d/dningratx/DraGon/1.3.7/` di fork tersebut, lalu buka Pull Request.
