using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace DraGon.Installer;

public sealed record InstallOptions(
    string TargetDirectory,
    string WorkspaceDirectory,
    bool CreateDesktopShortcut,
    bool CreateStartMenuShortcut,
    bool InitializeWorkspaceAndDataDirs,
    bool LaunchAfterInstall,
    IReadOnlyList<string>? SelectedComponents = null,
    bool AddToWindowsPath = true);

[SupportedOSPlatform("windows")]
public static class InstallerEngine
{
    private const string UninstallRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DraGon";

    public static string DefaultInstallDirectory => @"C:\DraGon";

    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "DraGon.lnk");

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "DraGon.lnk");

    public static async Task<(bool Success, string Message, string InstalledExePath)> RunInstallAsync(
        InstallOptions options,
        IProgress<(int Percent, string Status)>? progress = null)
    {
        try
        {
            var targetDir = Path.GetFullPath(options.TargetDirectory.Trim());
            var workspaceDir = string.IsNullOrWhiteSpace(options.WorkspaceDirectory)
                ? Path.Combine(targetDir, "www")
                : Path.GetFullPath(options.WorkspaceDirectory.Trim());

            progress?.Report((5, "Menghentikan proses DraGon dan layanan aktif (Apache, PHP, DB, Nginx)..."));
            StopRunningDraGonInstances(targetDir);

            progress?.Report((12, $"Menyiapkan direktori aplikasi custom: {targetDir}..."));
            Directory.CreateDirectory(targetDir);
            Directory.CreateDirectory(workspaceDir);

            progress?.Report((25, "Mengekstrak berkas aplikasi DraGon & DraGon.Elevator..."));
            await ExtractPayloadAsync(targetDir, progress);

            var installedMainExe = Path.Combine(targetDir, "DraGon.App.exe");
            if (!File.Exists(installedMainExe))
            {
                return (false, $"Berkas utama '{installedMainExe}' tidak ditemukan setelah ekstraksi.", string.Empty);
            }

            // Copy current installer executable as uninstaller
            var currentProcessPath = Environment.ProcessPath;
            var uninstallerPath = Path.Combine(targetDir, "DraGon-Setup.exe");
            if (!string.IsNullOrWhiteSpace(currentProcessPath) &&
                File.Exists(currentProcessPath) &&
                !string.Equals(Path.GetFullPath(currentProcessPath), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    File.Copy(currentProcessPath, uninstallerPath, overwrite: true);
                }
                catch
                {
                    // Ignore if single-file copy is locked
                }
            }

            IReadOnlyList<string> failedComponents = [];
            if (options.InitializeWorkspaceAndDataDirs)
            {
                progress?.Report((35, "Menyiapkan komponen runtime dan server yang dipilih..."));
                var (effectiveRuntimeDir, failures) = await ProvisionRuntimesAndSettingsAsync(
                    targetDir,
                    workspaceDir,
                    options.SelectedComponents,
                    options.AddToWindowsPath,
                    progress);
                failedComponents = failures;
                progress?.Report((85, $"Runtime siap digunakan di: {effectiveRuntimeDir}"));
            }

            if (options.CreateDesktopShortcut)
            {
                progress?.Report((88, "Membuat pintasan (shortcut) di Desktop..."));
                CreateWindowsShortcut(DesktopShortcutPath, installedMainExe, targetDir, "DraGon — Lingkungan Development Lokal Windows (.dra)");
            }

            if (options.CreateStartMenuShortcut)
            {
                progress?.Report((93, "Membuat pintasan di Start Menu Windows..."));
                CreateWindowsShortcut(StartMenuShortcutPath, installedMainExe, targetDir, "DraGon — Lingkungan Development Lokal Windows (.dra)");
            }

            progress?.Report((97, "Mendaftarkan aplikasi pada Windows Installed Apps..."));
            RegisterUninstallerInRegistry(targetDir, installedMainExe, uninstallerPath);

            if (failedComponents.Count > 0)
            {
                progress?.Report((100, $"Instalasi selesai dengan {failedComponents.Count} komponen gagal diunduh."));
                var failureSummary = string.Join("\n", failedComponents.Select(f => $"  - {f}"));
                return (
                    true,
                    $"DraGon berhasil dipasang di '{targetDir}', tetapi beberapa komponen gagal dipasang:\n{failureSummary}\n\nAnda dapat mencoba memasang ulang komponen tersebut melalui menu Packages di dalam aplikasi DraGon.",
                    installedMainExe);
            }

            progress?.Report((100, "Instalasi DraGon selesai! Seluruh runtime siap dijalankan dengan 'Start All'."));
            return (true, $"DraGon berhasil dipasang di '{targetDir}'.", installedMainExe);
        }
        catch (Exception ex)
        {
            return (false, $"Instalasi gagal: {ex.Message}", string.Empty);
        }
    }

    public static (bool Success, string Message) RunUninstall()
    {
        try
        {
            var installLocation = DefaultInstallDirectory;
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegistryKeyPath, writable: false))
            {
                if (key?.GetValue("InstallLocation") is string regLoc && !string.IsNullOrWhiteSpace(regLoc))
                {
                    installLocation = regLoc;
                }
            }

            StopRunningDraGonInstances(installLocation);

            if (File.Exists(DesktopShortcutPath))
            {
                File.Delete(DesktopShortcutPath);
            }

            if (File.Exists(StartMenuShortcutPath))
            {
                File.Delete(StartMenuShortcutPath);
            }

            Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistryKeyPath, throwOnMissingSubKey: false);

            if (Directory.Exists(installLocation))
            {
                foreach (var file in Directory.GetFiles(installLocation, "*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch
                    {
                        // Ignore if uninstaller binary itself is still running
                    }
                }
            }

            return (true, "Aplikasi DraGon dan pintasannya telah dihapus. Data proyek dan konfigurasi tetap disimpan dengan aman.");
        }
        catch (Exception ex)
        {
            return (false, $"Gagal menghapus instalasi: {ex.Message}");
        }
    }

    private static async Task ExtractPayloadAsync(string targetDir, IProgress<(int Percent, string Status)>? progress)
    {
        await Task.Run(() =>
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var resourceStream = assembly.GetManifestResourceStream("DraGonPayload.zip")
                ?? OpenFallbackPayloadStream();

            if (resourceStream is null)
            {
                throw new FileNotFoundException("Paket payload instalasi (DraGonPayload.zip) tidak ditemukan di dalam installer.");
            }

            using var archive = new ZipArchive(resourceStream, ZipArchiveMode.Read);
            var totalEntries = Math.Max(1, archive.Entries.Count);
            var processed = 0;

            var lastReportPct = -1;
            foreach (var entry in archive.Entries)
            {
                processed++;
                var destinationPath = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
                if (!destinationPath.StartsWith(Path.GetFullPath(targetDir), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(destinationPath);
                    continue;
                }

                var parentDir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrWhiteSpace(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                }

                SafeExtractEntryToFile(entry, destinationPath, targetDir);

                var pct = 15 + (int)((double)processed / totalEntries * 55.0);
                if (pct != lastReportPct || processed % 80 == 0 || processed == totalEntries)
                {
                    lastReportPct = pct;
                    progress?.Report((pct, $"Mengekstrak paket ({pct}%): {entry.Name}"));
                }
            }
        });
    }

    private static Stream? OpenFallbackPayloadStream()
    {
        var adjacentZip = Path.Combine(AppContext.BaseDirectory, "DraGonPayload.zip");
        return File.Exists(adjacentZip) ? File.OpenRead(adjacentZip) : null;
    }

    public static bool HasEmbeddedRuntimes()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var resourceStream = assembly.GetManifestResourceStream("DraGonPayload.zip")
                ?? OpenFallbackPayloadStream();

            if (resourceStream is null) return false;

            using var archive = new ZipArchive(resourceStream, ZipArchiveMode.Read);
            return archive.Entries.Any(e =>
                e.FullName.StartsWith("runtimes/", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(e.Name));
        }
        catch
        {
            return false;
        }
    }

    public static string GetFriendlyComponentName(string compId) => compId.ToLowerInvariant() switch
    {
        "apache" => "Apache HTTP Server 2.4",
        "nginx" => "Nginx Web Server 1.26",
        "php" or "php83" => "PHP 8.3 LTS FastCGI",
        "php84" => "PHP 8.4 Terbaru FastCGI",
        "mariadb" => "MariaDB Server 11.4 LTS",
        "composer" => "Composer Dependency Manager",
        "nodejs" => "Node.js 22 LTS & NPM",
        "phpmyadmin" => "phpMyAdmin Web GUI",
        "postgresql" => "PostgreSQL Server 17",
        "python" => "Python 3.12 Portable",
        _ => compId
    };

    public static string GetPrimaryFolderName(string compId) => compId.ToLowerInvariant() switch
    {
        "php83" or "php84" => "php",
        _ => compId.ToLowerInvariant()
    };

    public static bool IsComponentInstalled(string compId, string baseDir)
    {
        if (string.IsNullOrWhiteSpace(baseDir) || !Directory.Exists(baseDir)) return false;

        return compId.ToLowerInvariant() switch
        {
            "apache" => Directory.Exists(Path.Combine(baseDir, "apache")) &&
                        Directory.EnumerateFiles(Path.Combine(baseDir, "apache"), "httpd.exe", SearchOption.AllDirectories).Any(),
            "nginx" => Directory.Exists(Path.Combine(baseDir, "nginx")) &&
                       Directory.EnumerateFiles(Path.Combine(baseDir, "nginx"), "nginx.exe", SearchOption.AllDirectories).Any(),
            "php83" => Directory.Exists(Path.Combine(baseDir, "php")) &&
                       (Directory.GetDirectories(Path.Combine(baseDir, "php")).Any(d => d.Contains("8.3", StringComparison.OrdinalIgnoreCase)) ||
                        File.Exists(Path.Combine(baseDir, "php", "php.exe"))),
            "php84" => Directory.Exists(Path.Combine(baseDir, "php")) &&
                       Directory.GetDirectories(Path.Combine(baseDir, "php")).Any(d => d.Contains("8.4", StringComparison.OrdinalIgnoreCase)),
            "php" => Directory.Exists(Path.Combine(baseDir, "php")) &&
                     (File.Exists(Path.Combine(baseDir, "php", "php.exe")) ||
                      Directory.EnumerateFiles(Path.Combine(baseDir, "php"), "php.exe", SearchOption.AllDirectories).Any()),
            "mariadb" => Directory.Exists(Path.Combine(baseDir, "mariadb")) &&
                         Directory.EnumerateFiles(Path.Combine(baseDir, "mariadb"), "mysqld.exe", SearchOption.AllDirectories).Any(),
            "composer" => Directory.Exists(Path.Combine(baseDir, "composer")) &&
                          (Directory.EnumerateFiles(Path.Combine(baseDir, "composer"), "composer.phar", SearchOption.AllDirectories).Any() ||
                           Directory.EnumerateFiles(Path.Combine(baseDir, "composer"), "composer.bat", SearchOption.AllDirectories).Any()),
            "nodejs" => Directory.Exists(Path.Combine(baseDir, "nodejs")) &&
                        Directory.EnumerateFiles(Path.Combine(baseDir, "nodejs"), "node.exe", SearchOption.AllDirectories).Any(),
            "phpmyadmin" => Directory.Exists(Path.Combine(baseDir, "phpmyadmin")) &&
                            Directory.EnumerateFiles(Path.Combine(baseDir, "phpmyadmin"), "index.php", SearchOption.AllDirectories).Any(),
            "postgresql" => Directory.Exists(Path.Combine(baseDir, "postgresql")) &&
                            Directory.EnumerateFiles(Path.Combine(baseDir, "postgresql"), "postgres.exe", SearchOption.AllDirectories).Any(),
            "python" => Directory.Exists(Path.Combine(baseDir, "python")) &&
                        Directory.EnumerateFiles(Path.Combine(baseDir, "python"), "python.exe", SearchOption.AllDirectories).Any(),
            _ => false
        };
    }

    private static async Task<(string EffectiveRuntimeDir, IReadOnlyList<string> FailedComponents)> ProvisionRuntimesAndSettingsAsync(
        string targetDir,
        string workspaceDir,
        IReadOnlyList<string>? selectedComponents,
        bool addToWindowsPath,
        IProgress<(int Percent, string Status)>? progress)
    {
        var failedComponents = new List<string>();
        var appDataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DraGon");
        var configDir = Path.Combine(appDataRoot, "config");
        var localAppDataRuntimes = Path.Combine(appDataRoot, "runtimes");
        var targetCustomRuntimes = Path.Combine(targetDir, "runtimes");

        Directory.CreateDirectory(appDataRoot);
        Directory.CreateDirectory(configDir);
        Directory.CreateDirectory(Path.Combine(appDataRoot, "certs"));
        Directory.CreateDirectory(Path.Combine(appDataRoot, "logs"));
        Directory.CreateDirectory(Path.Combine(appDataRoot, "backups"));
        Directory.CreateDirectory(localAppDataRuntimes);
        Directory.CreateDirectory(targetCustomRuntimes);
        Directory.CreateDirectory(workspaceDir);

        var requestedComponents = selectedComponents != null
            ? selectedComponents.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string> { "apache", "php83", "mariadb", "composer", "nodejs", "phpmyadmin" };

        var candidateSourceDirs = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "runtimes"),
            Path.Combine(AppContext.BaseDirectory, "..", "runtimes"),
            Path.Combine(AppContext.BaseDirectory, "..", "dist", "runtimes"),
            localAppDataRuntimes,
            targetCustomRuntimes
        };

        var logger = new DraGon.Core.Services.AppLogger();
        var installer = new DraGon.Core.Services.RuntimeInstallerService(logger);
        var catalog = new DraGon.Core.Services.RuntimePackageCatalogService().CreateCatalog();

        if (requestedComponents.Count > 0)
        {
            var totalComponents = requestedComponents.Count;
            var slicePerComp = Math.Max(1, 50 / totalComponents);

            for (var i = 0; i < totalComponents; i++)
            {
                var compId = requestedComponents[i];
                var basePct = 35 + (i * slicePerComp);
                var compTitle = GetFriendlyComponentName(compId);

                progress?.Report((basePct, $"[{i + 1}/{totalComponents}] Memeriksa ketersediaan komponen: {compTitle}..."));

                // 1. Cek apakah sudah ada di target direktori
                if (IsComponentInstalled(compId, targetCustomRuntimes))
                {
                    progress?.Report((basePct + slicePerComp, $"[{i + 1}/{totalComponents}] {compTitle} sudah terpasang."));
                    continue;
                }

                // 2. Cek apakah ada di folder candidate lokal (misalnya offline bundle / cache PC)
                var foundLocal = false;
                foreach (var candidate in candidateSourceDirs.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (string.Equals(candidate, targetCustomRuntimes, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (IsComponentInstalled(compId, candidate))
                    {
                        var folderName = GetPrimaryFolderName(compId);
                        var srcFolder = Path.Combine(candidate, folderName);
                        var dstFolder = Path.Combine(targetCustomRuntimes, folderName);
                        progress?.Report((basePct + (slicePerComp / 2), $"[{i + 1}/{totalComponents}] Menyiapkan {compTitle} dari paket lokal..."));
                        EnsureDirectoryLinkOrCopy(srcFolder, dstFolder);
                        foundLocal = true;
                        break;
                    }
                }

                if (foundLocal && IsComponentInstalled(compId, targetCustomRuntimes))
                {
                    continue;
                }

                // 3. Jika belum ada lokal (Net Installer mode), unduh langsung dari server resmi
                progress?.Report((basePct, $"[{i + 1}/{totalComponents}] Mengunduh {compTitle} dari sumber resmi..."));
                var (compOk, compMsg) = await DownloadAndInstallSelectedComponentAsync(
                    compId,
                    targetCustomRuntimes,
                    installer,
                    catalog,
                    progress,
                    basePct,
                    slicePerComp);

                if (!compOk)
                {
                    failedComponents.Add($"{compTitle}: {compMsg}");
                    progress?.Report((basePct + slicePerComp, $"[{i + 1}/{totalComponents}] Gagal memasang {compTitle}: {compMsg}"));
                }
            }
        }

        var effectiveRuntimeDir = DraGon.Core.Services.DraGonPaths.HasInstalledRuntimes(targetCustomRuntimes)
            ? targetCustomRuntimes
            : localAppDataRuntimes;

        // Otomatis konfigurasi php.ini dan inisialisasi data MariaDB jika belum siap
        progress?.Report((86, "Mengonfigurasi ekstensi php.ini & data storage database..."));
        EnsurePhpIniConfigured(effectiveRuntimeDir);
        EnsureDatabaseDataInitialized(effectiveRuntimeDir);

        // Mendaftarkan direktori runtime ke Windows User PATH untuk Command Prompt
        if (addToWindowsPath)
        {
            progress?.Report((90, "Mendaftarkan komponen runtime ke Windows PATH untuk Command Prompt..."));
            try
            {
                var (changed, activePaths) = DraGon.Core.Services.EnvironmentPathService.SyncUserEnvironmentPath(effectiveRuntimeDir);
                if (activePaths.Count > 0)
                {
                    progress?.Report((92, $"PATH aktif ({activePaths.Count} paket terdaftar di CMD/PowerShell)."));
                }
            }
            catch
            {
                // Abaikan jika ada pembatasan environment
            }
        }

        // Create sample welcome project if workspace is empty
        var welcomeProjectDir = Path.Combine(workspaceDir, "welcome");
        var welcomeIndexPhp = Path.Combine(welcomeProjectDir, "index.php");
        if (!File.Exists(welcomeIndexPhp))
        {
            Directory.CreateDirectory(welcomeProjectDir);
            File.WriteAllText(welcomeIndexPhp,
                """
                <?php
                header('Content-Type: text/html; charset=utf-8');
                ?>
                <!DOCTYPE html>
                <html lang="id">
                <head>
                    <meta charset="utf-8" />
                    <title>DraGon Local Development Environment (.dra)</title>
                    <style>
                        body { background:#0B0F17; color:#F8FAFC; font-family:Segoe UI, sans-serif; padding:48px; text-align:center; }
                        .card { max-width:640px; margin:0 auto; background:#161F30; border:1px solid #283548; border-radius:12px; padding:32px; }
                        h1 { color:#FF6B35; margin-top:0; }
                        .badge { display:inline-block; background:#0F2922; color:#10B981; padding:6px 14px; border-radius:999px; font-weight:bold; }
                    </style>
                </head>
                <body>
                    <div class="card">
                        <h1>DraGon (.dra) Aktif!</h1>
                        <p class="badge">PHP <?= PHP_VERSION ?> • <?= $_SERVER['SERVER_SOFTWARE'] ?? 'DraGon Web Server' ?></p>
                        <p>Lingkungan development lokal DraGon sudah berjalan dan siap melayani proyek PHP, Laravel, serta Node.js Anda.</p>
                    </div>
                </body>
                </html>
                """,
                new UTF8Encoding(false));
        }

        // Tentukan web server preferensi berdasarkan pilihan user
        var preferredWebServer = requestedComponents.Contains("nginx", StringComparer.OrdinalIgnoreCase) &&
                                 !requestedComponents.Contains("apache", StringComparer.OrdinalIgnoreCase)
            ? "Nginx"
            : "Apache";

        var selectedPhpId = requestedComponents.Contains("php84", StringComparer.OrdinalIgnoreCase)
            ? "php-8.4"
            : (requestedComponents.Contains("php83", StringComparer.OrdinalIgnoreCase) || requestedComponents.Contains("php", StringComparer.OrdinalIgnoreCase) ? "php-8.3" : "");

        var selectedDbId = requestedComponents.Contains("mariadb", StringComparer.OrdinalIgnoreCase)
            ? "mariadb-11.4"
            : (requestedComponents.Contains("mysql", StringComparer.OrdinalIgnoreCase) ? "mysql-8.4" : "");

        // Save settings.json pointing to the custom application folder, custom workspace, and ready runtime folder
        var settingsPath = Path.Combine(configDir, "settings.json");
        var settingsObj = new
        {
            applicationFolderPath = targetDir,
            workspacePath = workspaceDir,
            runtimeBasePath = effectiveRuntimeDir,
            preferredWebServer,
            webServerPort = 8080,
            webServerHttpsPort = 8443,
            apachePort = 80,
            apacheHttpsPort = 443,
            databasePort = 3306,
            phpCgiPort = 9000,
            enableLocalHttps = true,
            selectedPhpVersionId = selectedPhpId,
            selectedDatabaseVersionId = selectedDbId,
            preferredBrowser = "SystemDefault",
            customBrowserPath = "",
            runOnWindowsStartup = false,
            theme = "Dark"
        };

        var json = JsonSerializer.Serialize(settingsObj, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(settingsPath, json, new UTF8Encoding(false));

        return (effectiveRuntimeDir, failedComponents);
    }

    private static async Task<(bool Success, string Message)> DownloadAndInstallSelectedComponentAsync(
        string compId,
        string targetRuntimesDir,
        DraGon.Core.Services.RuntimeInstallerService installer,
        IReadOnlyList<DraGon.Core.Models.RuntimePackageInfo> catalog,
        IProgress<(int Percent, string Status)>? progress,
        int basePct,
        int pctSlice)
    {
        try
        {
            var compLower = compId.ToLowerInvariant();
            switch (compLower)
            {
                case "php":
                case "php83":
                {
                    var phpPresets = installer.GetPhpVersionPresets();
                    var preset = phpPresets.FirstOrDefault(p => p.FolderName.Contains("8.3")) ?? phpPresets.FirstOrDefault();
                    if (preset != null)
                    {
                        var subProgress = new Progress<(double Percent, string Status)>(p =>
                        {
                            var currentPct = basePct + (int)(p.Percent / 100.0 * pctSlice);
                            progress?.Report((currentPct, $"[{preset.DisplayName}] {p.Status}"));
                        });
                        var (ok, msg, _) = await installer.DownloadAndInstallVersionPresetAsync(preset, targetRuntimesDir, subProgress);
                        return (ok, msg);
                    }
                    return (false, "Preset PHP 8.3 tidak ditemukan.");
                }
                case "php84":
                {
                    var phpPresets = installer.GetPhpVersionPresets();
                    var preset = phpPresets.FirstOrDefault(p => p.FolderName.Contains("8.4")) ?? phpPresets.FirstOrDefault();
                    if (preset != null)
                    {
                        var subProgress = new Progress<(double Percent, string Status)>(p =>
                        {
                            var currentPct = basePct + (int)(p.Percent / 100.0 * pctSlice);
                            progress?.Report((currentPct, $"[{preset.DisplayName}] {p.Status}"));
                        });
                        var (ok, msg, _) = await installer.DownloadAndInstallVersionPresetAsync(preset, targetRuntimesDir, subProgress);
                        return (ok, msg);
                    }
                    return (false, "Preset PHP 8.4 tidak ditemukan.");
                }
                case "mariadb":
                {
                    var dbPresets = installer.GetDatabaseVersionPresets();
                    var preset = dbPresets.FirstOrDefault(p => p.FolderName.Contains("mariadb-11.4"))
                        ?? dbPresets.FirstOrDefault(p => p.FolderName.Contains("mariadb"))
                        ?? dbPresets.FirstOrDefault();
                    if (preset != null)
                    {
                        var subProgress = new Progress<(double Percent, string Status)>(p =>
                        {
                            var currentPct = basePct + (int)(p.Percent / 100.0 * pctSlice);
                            progress?.Report((currentPct, $"[{preset.DisplayName}] {p.Status}"));
                        });
                        var (ok, msg, _) = await installer.DownloadAndInstallVersionPresetAsync(preset, targetRuntimesDir, subProgress);
                        return (ok, msg);
                    }
                    return (false, "Preset MariaDB tidak ditemukan.");
                }
                default:
                {
                    var pkg = catalog.FirstOrDefault(c => string.Equals(c.Id, compLower, StringComparison.OrdinalIgnoreCase));
                    if (pkg != null)
                    {
                        var subProgress = new Progress<(double Percent, string Status)>(p =>
                        {
                            var currentPct = basePct + (int)(p.Percent / 100.0 * pctSlice);
                            progress?.Report((currentPct, $"[{pkg.Name}] {p.Status}"));
                        });
                        return await installer.DownloadAndInstallOfficialArchiveAsync(pkg, targetRuntimesDir, subProgress);
                    }
                    return (false, $"Komponen '{compId}' tidak ditemukan di katalog.");
                }
            }
        }
        catch (Exception ex)
        {
            progress?.Report((basePct + pctSlice, $"Peringatan: Gagal mengunduh {compId} ({ex.Message}). Anda dapat memasangnya nanti melalui DraGon."));
            return (false, ex.Message);
        }
    }

    private static void EnsurePhpIniConfigured(string runtimeDir)
    {
        try
        {
            var phpRoot = Path.Combine(runtimeDir, "php");
            if (!Directory.Exists(phpRoot)) return;

            var phpDirs = Directory.GetDirectories(phpRoot).ToList();
            if (File.Exists(Path.Combine(phpRoot, "php.exe"))) phpDirs.Add(phpRoot);

            foreach (var dir in phpDirs)
            {
                var iniPath = Path.Combine(dir, "php.ini");
                if (File.Exists(iniPath)) continue;

                var devTemplate = Path.Combine(dir, "php.ini-development");
                var prodTemplate = Path.Combine(dir, "php.ini-production");
                var template = File.Exists(devTemplate) ? devTemplate : File.Exists(prodTemplate) ? prodTemplate : null;
                if (template is null) continue;

                var content = File.ReadAllText(template);
                var targetExts = new[] { "curl", "fileinfo", "gd", "mbstring", "mysqli", "openssl", "pdo_mysql", "zip", "exif" };
                foreach (var ext in targetExts)
                {
                    content = content.Replace($";extension={ext}", $"extension={ext}");
                }
                File.WriteAllText(iniPath, content, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Abaikan error minor jika php.ini sudah terkonfigurasi
        }
    }

    private static void EnsureDatabaseDataInitialized(string runtimeDir)
    {
        try
        {
            foreach (var rootName in new[] { "mariadb", "mysql" })
            {
                var dbRoot = Path.Combine(runtimeDir, rootName);
                if (!Directory.Exists(dbRoot)) continue;

                var candidateDirs = Directory.GetDirectories(dbRoot).ToList();
                if (File.Exists(Path.Combine(dbRoot, "bin", "mysqld.exe"))) candidateDirs.Add(dbRoot);

                foreach (var dir in candidateDirs)
                {
                    var dataDir = Path.Combine(dir, "data");
                    if (Directory.Exists(dataDir) && Directory.EnumerateFileSystemEntries(dataDir).Any()) continue;

                    var installDbExe = Path.Combine(dir, "bin", "mariadb-install-db.exe");
                    if (!File.Exists(installDbExe)) installDbExe = Path.Combine(dir, "bin", "mysql_install_db.exe");
                    if (!File.Exists(installDbExe)) continue;

                    Directory.CreateDirectory(dataDir);
                    var psi = new ProcessStartInfo
                    {
                        FileName = installDbExe,
                        Arguments = $"--datadir=\"{dataDir}\"",
                        WorkingDirectory = dir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    };
                    using var proc = Process.Start(psi);
                    proc?.WaitForExit(15000);
                }
            }
        }
        catch
        {
            // Abaikan error jika proses inisialisasi database ditangani runtime
        }
    }

    private static void EnsureDirectoryLinkOrCopy(string sourceDir, string targetDir)
    {
        try
        {
            if (Directory.Exists(targetDir))
            {
                var info = new DirectoryInfo(targetDir);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return;
                }

                if (!Directory.EnumerateFileSystemEntries(targetDir).Any())
                {
                    Directory.Delete(targetDir, recursive: false);
                }
                else
                {
                    return;
                }
            }

            // Create fast NTFS directory junction (`mklink /J`) so custom application folder has immediate access without duplicating 500MB
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{targetDir}\" \"{sourceDir}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            proc?.WaitForExit(5000);
            if (proc?.ExitCode == 0 && Directory.Exists(targetDir))
            {
                return;
            }
        }
        catch
        {
            // Fallback to directory creation if junction not supported
        }

        Directory.CreateDirectory(targetDir);
    }

    private static void SafeExtractEntryToFile(ZipArchiveEntry entry, string destinationPath, string? targetDir)
    {
        const int maxRetries = 6;
        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                entry.ExtractToFile(destinationPath, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < maxRetries)
            {
                // File sedang di-lock oleh proses aktif (misal httpd.exe, mysqld.exe, php-cgi.exe).
                // Hentikan proses yang mengunci dan tunggu sesaat.
                StopRunningDraGonInstances(targetDir ?? Path.GetDirectoryName(destinationPath));
                Thread.Sleep(attempt * 250);
            }
        }
    }

    private static void StopRunningDraGonInstances(string? targetDir = null)
    {
        // 1. Hentikan aplikasi GUI & elevator DraGon
        foreach (var procName in new[] { "DraGon.App", "DraGon.Elevator" })
        {
            KillProcessesByName(procName);
        }

        // 2. Hentikan seluruh service runtime lokal (Apache httpd, PHP FastCGI php-cgi, MariaDB mysqld/mariadbd, Nginx, PostgreSQL)
        var runtimeProcessNames = new[] { "httpd", "php-cgi", "mysqld", "mariadbd", "nginx", "postgres" };
        foreach (var procName in runtimeProcessNames)
        {
            foreach (var proc in Process.GetProcessesByName(procName))
            {
                try
                {
                    var shouldKill = false;
                    try
                    {
                        var exePath = proc.MainModule?.FileName;
                        if (!string.IsNullOrWhiteSpace(exePath))
                        {
                            var fullExe = Path.GetFullPath(exePath);
                            if (fullExe.Contains("DraGon", StringComparison.OrdinalIgnoreCase) ||
                                (!string.IsNullOrWhiteSpace(targetDir) && fullExe.StartsWith(Path.GetFullPath(targetDir), StringComparison.OrdinalIgnoreCase)))
                            {
                                shouldKill = true;
                            }
                        }
                    }
                    catch
                    {
                        // Jika akses MainModule ditolak karena hak akses, tetap hentikan jika nama proses cocok
                        shouldKill = true;
                    }

                    if (shouldKill)
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(3000);
                    }
                }
                catch
                {
                    // Ignore
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        // Berikan jeda waktu agar Windows filesystem melepas file lock sepenuhnya
        Thread.Sleep(500);
    }

    private static void KillProcessesByName(string procName)
    {
        foreach (var proc in Process.GetProcessesByName(procName))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
            catch
            {
                // Ignore
            }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private static void CreateWindowsShortcut(string shortcutFilePath, string targetExePath, string workingDir, string description)
    {
        try
        {
            var shortcutDir = Path.GetDirectoryName(shortcutFilePath);
            if (!string.IsNullOrWhiteSpace(shortcutDir))
            {
                Directory.CreateDirectory(shortcutDir);
            }

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return;
            }

            var shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return;
            }

            var shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                [shortcutFilePath]);

            if (shortcut is null)
            {
                return;
            }

            var scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, [targetExePath]);
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, [workingDir]);
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, [description]);
            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, [$"{targetExePath},0"]);
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        catch
        {
            // Ignore shortcut creation failure if restricted by policy
        }
    }

    private static void RegisterUninstallerInRegistry(string installDir, string mainExePath, string uninstallerPath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UninstallRegistryKeyPath, writable: true);
            if (key is null)
            {
                return;
            }

            key.SetValue("DisplayName", "DraGon — Local Development Environment (.dra)");
            key.SetValue("DisplayVersion", "1.0.0");
            key.SetValue("Publisher", "DraGon Local Dev");
            key.SetValue("InstallLocation", installDir);
            key.SetValue("DisplayIcon", mainExePath);
            key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        catch
        {
            // Ignore registry errors
        }
    }
}
