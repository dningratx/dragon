# DraGon v1.3.7 — Perbaikan Instalasi Apache, PHP & Pelaporan Error Runtime

> **Tanggal Rilis:** 28 Desember 2026  
> **Versi:** `v1.3.7`  
> **Arsitektur:** Windows x64 (`win-x64`)  
> **Target Framework:** .NET 10 (LTS)

---

## Sorotan Pembaruan v1.3.7

### Perbaikan Instalasi Apache, PHP & Runtime di Komputer Lain
- **Pembaruan URL Rilis & Fallback Otomatis (`RuntimeInstallerService` & `RuntimePackageCatalogService`):** Memperbarui URL resmi PHP (`8.5.14`, `8.4.29`, `8.3.38`, `8.2.37`, serta arsip `8.1.34`/`8.0.30`) dan Apache (`2.4.72 Win64`). Jika suatu saat URL utama mengembalikan `404` atau halaman `text/html`, installer otomatis mencari URL terbaru melalui `windows.php.net/downloads/releases/releases.json`, direktori `/archives/`, atau halaman unduhan resmi Apache Lounge.
- **Validasi Arsip ZIP, Proxy Sistem, & Izin Folder:** Menambahkan pengecekan `Content-Type` dan header biner ZIP (`PK`) sebelum ekstraksi (baik saat unduh otomatis maupun `Impor ZIP`), meneruskan kredensial proxy sistem (`DefaultProxyCredentials`) dengan `User-Agent` standar browser, serta memverifikasi izin tulis folder runtime sebelum memulai unduhan.
- **Pesan Status & Error Persisten di Aplikasi & Net Installer:**
  - Di **DraGon.App (Packages)**: pesan hasil/error instalasi tetap tampil di kartu paket setelah proses selesai (tidak lagi hilang begitu progress bar tertutup) dan semua exception ditangani dengan notifikasi `Error`.
  - Di **DraGon-Setup.exe (Net Installer)**: wizard kini memeriksa hasil pemasangan setiap komponen dan menampilkan peringatan jelas berisi daftar komponen yang gagal beserta alasannya, bukan melaporkan selesai tanpa pesan.

### Pembaruan Sebelumnya (v1.3.6)

### Perbaikan Akses Proyek `.dra` dari Folder Mana Saja (Di Luar `C:\DraGon\www`)
- **Izin Direktori Induk Proyek pada Apache VirtualHost (`ServerConfigGenerator`):** Untuk proyek di luar `WorkspacePath` (`C:\DraGon\www`) yang memiliki `DocumentRoot` di subfolder (seperti `public` pada Laravel), Apache kini juga memberikan blok `<Directory "{projectRoot}">` (`Require all granted`), sehingga symlink seperti `public/storage` tidak lagi ditolak `403 Forbidden`. Path `DocumentRoot` pada Apache dan Nginx juga dinormalisasi tanpa trailing slash.
- **Reload Otomatis Web Server pada Tombol `Buka` (`OpenProjectInBrowserAsync`):** Tombol **Buka** kini menganalisis ulang folder proyek, menampilkan notifikasi jika folder proyek tidak ditemukan, mendeteksi perubahan konfigurasi virtual host atau sertifikat SSL yang baru diterbitkan, dan otomatis memuat ulang Apache/Nginx aktif agar domain `.dra` tidak jatuh ke VirtualHost default `C:\DraGon\www`.
- **Perbaikan Pemilihan Folder Kustom di Form Proyek (`BrowseProjectFolderForForm`):** Memilih folder proyek yang sudah ada dari luar `C:\DraGon\www` kini otomatis beralih ke mode `Existing` dan tidak lagi tertimpa kembali ke `C:\DraGon\www\<nama>` saat nama proyek diisi otomatis.
- **Dukungan Suffix Domain Kustom pada Browser Launcher:** `ExternalLauncherService.OpenProjectInBrowser` kini memvalidasi domain menggunakan `HostnameSuffix` aktif (dengan fallback `.dra`).

### Pembaruan Sebelumnya (v1.3.5)

### Redesign Antarmuka Compact & Minimalis
- **Tata Letak Lebih Padat & Terstruktur:** Ukuran jendela default `680×400` dengan sidebar monokrom `118px`, garis indikator aktif `2px`, serta top bar aksi layanan (`▶ Start`, `■ Stop`, `↻ Reload`, `Segarkan`) yang dipisahkan dari pintasan cepat (`PMA`, `DB`, `PHP Info`).
- **Palet Netral Dark & Light Theme:** Menggunakan palet netral charcoal (`#0E0E10`–`#222227`) untuk Dark Theme dan zinc/putih (`#F6F6F7`–`#FFFFFF`) untuk Light Theme dengan satu aksen **Dragon Ember** (`#EA580C`). Memperbaiki warna banner pembaruan agar tetap terbaca baik pada Light Theme.
- **Tipografi & Hierarki Bersih:** Menggunakan `Segoe UI Variable Text` untuk UI dan `Cascadia Mono` untuk port, PID, path, ekstensi PHP, serta log. Seluruh emoji dekoratif pada tombol, navigasi, dan label dihapus demi keterbacaan yang konsisten.
- **Efisiensi Ruang di Seluruh 5 Menu:**
  - *Dashboard:* Kartu layanan 2 kolom dengan metadata port/PID/versi inline.
  - *Services:* *PHP Version Switcher* dan *Database Version Switcher* diletakkan berdampingan (2 kolom) untuk menghemat ruang vertikal.
  - *Settings:* Input port ditata dalam grid `3×2` yang lebih lega dan mudah dibaca.
- **Standar Desain & Kode (`Antislop-AI` + `DESIGN.md`):** Memasang aturan `antislop-ui` dan `antislop-code` (v3.2.32) beserta [DESIGN.md](DESIGN.md) untuk menjaga konsistensi desain dan kebersihan komentar kode.

### Pembaruan Sebelumnya (v1.3.4)

### Perbaikan Public Tunnel / Share 1-Klik (`cloudflared`)
- **Reverse Proxy Lokal per-Tunnel (`TunnelReverseProxy`):** Mengganti penggunaan `--http-host-header` di `cloudflared` dengan reverse proxy HTTP/1.1 lokal ringan (`127.0.0.1:<port acak>`) per proyek, sehingga browser tetap bertahan di URL `https://*.trycloudflare.com` dan tidak lagi redirect balik ke domain lokal (`.dra`).
- **Dukungan `X-Forwarded-Proto`, `X-Forwarded-Host`, & `X-Forwarded-Port` pada Nginx dan Apache:**
  - Konfigurasi Nginx kini dilengkapi `map` untuk meneruskan `HTTPS`, `HTTP_HOST`, `SERVER_NAME`, dan `SERVER_PORT` ke PHP FastCGI secara otomatis saat request datang melalui tunnel.
  - Konfigurasi Apache dilengkapi `SetEnvIfNoCase` dan `ProxyFCGISetEnvIf` agar framework PHP mengenali protokol HTTPS dan host publik tunnel.
- **Penulisan Ulang Otomatis Redirect, Cookie, & URL Respons:**
  - Menulis ulang header `Location` (`301`/`302`/`307`/`308`) yang mengarah ke domain lokal (`.dra`, `127.0.0.1`, `localhost`) menjadi URL publik `https://*.trycloudflare.com`.
  - Menghapus atribut `Domain=<domain lokal>` pada `Set-Cookie` agar sesi login tetap aktif di domain publik.
  - Menulis ulang referensi URL domain lokal pada respons `HTML`, `CSS`, `JS`, dan `JSON` (membantu WordPress & Laravel dengan `APP_URL` lokal agar aset dan form tetap bekerja tanpa ubah konfigurasi manual).

> **Catatan Setelah Upgrade:**  
> Restart layanan **Nginx** / **Apache** sekali di DraGon agar konfigurasi `X-Forwarded-*` terbaru diterapkan sebelum menggunakan tombol **`🌐 Share`**.

### Pembaruan Sebelumnya (v1.3.3)

### Perbaikan Bug & Sinkronisasi Sistem
- **Perbaikan Auto-Updater Patch (`PrepareAndLaunchPatchUpdater`):** Mengganti pengoperan argumen `powershell.exe -File` dari tanda kutip tunggal manual ke `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`), sehingga `Expand-Archive` tidak lagi gagal membaca path ZIP dan tidak memicu notifikasi update berulang setelah patch dipasang.
- **Perbaikan Sinkronisasi PHP & Database CLI di Terminal & Windows `PATH`:**
  - Memperbaiki pencocokan `SelectedPhpVersionId` (mis. `php-8.4-8.4.27` terhadap folder `php-8.4`) dan `SelectedDatabaseVersionId` di `EnvironmentPathService` agar `php -v` di Terminal DraGon maupun Command Prompt selalu mengikuti versi aktif yang dipilih.
  - Memperbarui `ExternalLauncherService.InjectRuntimePathsToEnvironment` agar memprioritaskan hanya versi PHP & Database aktif serta menyaring entri versi lama dari `PATH`.
- **Penyempurnaan UI Dashboard Compact:**
  - Ukuran jendela awal dibuat lebih ringkas dan pas (`700×410`).
  - Tombol aksi top bar (`PMA`, `DB`, `PHP`, `Start`, `Stop`, `Reload`, `Refresh`) diratakan ke kiri tanpa teks ringkasan berlebih.
  - Card layanan disederhanakan tanpa teks status `"Berjalan"` / `"Berhenti"` sehingga judul layanan (seperti `MariaDB / MySQL Database`) tampil utuh dengan titik indikator warna.

> **Catatan Upgrade untuk Pengguna v1.3.1 / v1.3.2:**  
> Karena perbaikan auto-updater patch baru tersedia mulai rilis ini, pengguna **v1.3.1** dan **v1.3.2** disarankan memperbarui satu kali menggunakan **`DraGon-Setup.exe`** (Net Installer) atau menimpa `DraGon.App.exe` dari **`DraGon-win-x64.zip`**. Setelah berada di `v1.3.3`, pembaruan Patch berikutnya akan berjalan otomatis.

### Fitur Sebelumnya (v1.3.x): Public Tunnel / Share 1-Klik (Cloudflare Tunnel)
- **Bagikan Situs `.dra` ke Internet Sementara:** Klik tombol **`🌐 Share`** di kartu proyek untuk mengekspos virtual host `.dra` lokal ke URL publik `https://*.trycloudflare.com` tanpa perlu akun Cloudflare.
- **Integrasi On-Demand `cloudflared.exe`:** Paket `cloudflared` tersedia di menu **Packages** dan dapat diunduh otomatis (~35 MB) saat Anda menekan **`🌐 Share`** untuk pertama kali.
- **Otomatisasi Alur Kerja:** Otomatis menyalakan Web Server (Nginx/Apache) & PHP-CGI jika belum aktif, menampilkan bar URL publik di kartu proyek lengkap dengan tombol **`📋 Salin`** dan **`↗ Buka`**, serta menyalin URL langsung ke clipboard.
- **Aman & Terkelola:** Proses tunnel berjalan di latar belakang per proyek dan otomatis dibersihkan saat menekan **`⏹ Stop Share`**, **Stop All Services**, atau saat aplikasi ditutup.

### Perbaikan & Fitur Sebelumnya (v1.2.x)
- **Sinkronisasi Portal `localhost` (`index.php` Root Workspace):** Memperbaiki sinkronisasi daftar proyek lokal (`.dra`) antara root `localhost` dan `localhost/welcome/` sambil melindungi file `index.php` kustom pengguna.

### Sorotan Fitur v1.2.x (Net Installer Modular)

### 1. Arsitektur Net Installer (Web Installer) Ramping
- **Tanpa Komponen Bawaan Berat di Awal:** File installer kini dibuat ramping tanpa membundel ratusan MB berkas runtime lokal di dalam payload.
- **Ukuran Installer Ringan & Bersih:** Installer hanya mengemas binary inti aplikasi (`DraGon.App.exe` dan `DraGon.Elevator.exe`).
- **Selalu Mendapatkan Versi Resmi Segar:** Komponen diunduh langsung dari server vendor resmi saat instalasi (windows.php.net, apachelounge.com, mariadb.org, getcomposer.org, nodejs.org, python.org, enterprisedb.com).

### 2. Antarmuka Pemilihan Komponen Interaktif di Wizard Instalasi
- **Katalog Pilihan Komponen Lengkap dengan Badge Ukuran:**
  - **Web Server:** Apache HTTP Server 2.4 (~15 MB) & Nginx Web Server 1.26 (~2 MB).
  - **PHP FastCGI:** PHP 8.3 LTS (~35 MB) & PHP 8.4 Terbaru (~35 MB).
  - **Database:** MariaDB Server 11.4 LTS (~95 MB) & PostgreSQL Server 17 (~315 MB).
  - **Manajer Paket & Tooling:** Composer (~4 MB) & Node.js 22 LTS + NPM (~35 MB).
  - **Antarmuka & Bahasa Lain:** phpMyAdmin Web GUI (~16 MB) & Python 3.12 Embeddable (~11 MB).
- **Tombol Preset 1-Klik:**
  - `Standar (Apache)`: Memilih Apache, PHP 8.3 LTS, MariaDB 11.4 LTS, Composer, Node.js 22 LTS, dan phpMyAdmin.
  - `Stack Nginx`: Memilih Nginx, PHP 8.3 LTS, MariaDB 11.4 LTS, Composer, Node.js 22 LTS, dan phpMyAdmin.
  - `Pilih Semua`: Memilih seluruh komponen untuk pengembang full-stack.
  - `Hanya Inti DraGon`: Pemasangan minimal hanya core DraGon tanpa komponen runtime.
- **Kalkulator Estimasi Ukuran Unduhan Real-Time:** Menghitung total MB perkiraan unduhan secara langsung saat checkbox dipilih atau diubah.

### 3. Otomatisasi Instalasi & Integrasi Sistem Operasi
- **Pelacakan Unduhan Asinkron & Ekstraksi:** Menampilkan progres byte per detik, persentase unduh, dan proses ekstraksi secara transparan.
- **Inisialisasi & Konfigurasi Cerdas Otomatis:**
  - Otomatis mengaktifkan ekstensi populer pada `php.ini` (`curl`, `fileinfo`, `gd`, `mbstring`, `mysqli`, `openssl`, `pdo_mysql`, `zip`).
  - Menjalankan `mariadb-install-db` secara otomatis untuk penyiapan direktori database dan pengguna root.
  - Menyesuaikan pengaturan `preferredWebServer` di `settings.json` secara otomatis sesuai pilihan server pengguna.
  - Mendaftarkan direktori komponen runtime ke **Windows User PATH** agar `php`, `composer`, dan `node` langsung dapat dipanggil di Command Prompt / PowerShell.

### 4. Skrip Build Installer Fleksibel (`scripts/build-installer.ps1`)
- Mendukung parameter `-Mode Online` (default, menghasilkan Net Installer ramping).
- Mendukung parameter `-Mode Offline` (menghasilkan full offline bundle installer bagi kebutuhan offline PC).

---

## 📦 Berkas Distribusi Rilis (Release Assets)

| Berkas | Tipe Paket | Deskripsi & Kegunaan |
| :--- | :--- | :--- |
| **`DraGon-Setup.exe`** / **`DraGon-WebSetup.exe`** | **Net Installer (Online)** | Installer GUI mandiri ramping dengan pilihan unduhan komponen on-demand. |
| **`DraGon-win-x64.zip`** | **Portable ZIP** | Paket arsip portabel siap ekstrak tanpa instalasi registry. |
| **`DraGon-Patch-v1.3.7.zip`** | **Delta / Patch** | Paket pembaruan kecil untuk pengguna versi `v1.3.3+`. |
| **`update-manifest.json`** | **Update Feed** | Metadata manifes untuk endpoint update server DraGon. |

---

## 🚀 Panduan Memasang Pembaruan

### Opsi A: Menggunakan Net Installer (Rekomendasi untuk Instalasi Baru)
1. Unduh **`DraGon-Setup.exe`** (atau **`DraGon-WebSetup.exe`**).
2. Jalankan file setup wizard.
3. Tentukan folder aplikasi dan folder workspace proyek.
4. Pilih komponen server, PHP, database, atau tools yang diinginkan.
5. Klik **Pasang DraGon Sekarang (Install)**. Komponen akan otomatis diunduh dan dikonfigurasi hingga selesai!

### Opsi B: Melalui Tombol Update di Aplikasi DraGon
1. Buka aplikasi **DraGon**.
2. Masuk ke menu **Pengaturan (Settings)**.
3. Gulir ke bagian **"5. Pembaruan Aplikasi & Patch Inkremental"**.
4. Klik **"🔄 Periksa Pembaruan"** dan klik **"⚡ Pasang Update Kecil (Patch)"**.
