using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using DraGon.Core.Models;

namespace DraGon.Core.Services;

public sealed partial class RuntimeInstallerService
{
    private const string PhpReleasesJsonUrl = "https://windows.php.net/downloads/releases/releases.json";
    private const string ApacheLoungeDownloadPageUrl = "https://www.apachelounge.com/download/";

    private static readonly HttpClient SharedHttpClient = CreateHttpClient();
    private readonly AppLogger _logger;

    public RuntimeInstallerService(AppLogger logger)
    {
        _logger = logger;
    }

    public IReadOnlyList<DownloadableVersionPreset> GetPhpVersionPresets() =>
    [
        new("php", "php-8.5.14", "PHP 8.5.14 (VS17 x64 - Terbaru)", "https://windows.php.net/downloads/releases/php-8.5.14-Win32-vs17-x64.zip"),
        new("php", "php-8.4.29", "PHP 8.4.29 (VS17 x64 - Stabil)", "https://windows.php.net/downloads/releases/php-8.4.29-Win32-vs17-x64.zip"),
        new("php", "php-8.3.38", "PHP 8.3.38 (VS16 x64 - Populer Laravel)", "https://windows.php.net/downloads/releases/php-8.3.38-Win32-vs16-x64.zip"),
        new("php", "php-8.2.37", "PHP 8.2.37 (VS16 x64 - Kompatibel)", "https://windows.php.net/downloads/releases/php-8.2.37-Win32-vs16-x64.zip"),
        new("php", "php-8.1.34", "PHP 8.1.34 (VS16 x64 - Legacy)", "https://windows.php.net/downloads/releases/archives/php-8.1.34-Win32-vs16-x64.zip"),
        new("php", "php-8.0.30", "PHP 8.0.30 (VS16 x64 - Legacy)", "https://windows.php.net/downloads/releases/archives/php-8.0.30-Win32-vs16-x64.zip")
    ];

    public IReadOnlyList<DownloadableVersionPreset> GetDatabaseVersionPresets() =>
    [
        new("mariadb", "mysql-8.4.11", "MySQL 8.4.11 LTS (Oracle Resmi x64)", "https://cdn.mysql.com/Downloads/MySQL-8.4/mysql-8.4.11-winx64.zip"),
        new("mariadb", "mysql-8.0.45", "MySQL 8.0.45 (Oracle Resmi x64)", "https://cdn.mysql.com/Downloads/MySQL-8.0/mysql-8.0.45-winx64.zip"),
        new("mariadb", "mysql-9.1.0", "MySQL 9.1.0 Innovation (Oracle Resmi x64)", "https://cdn.mysql.com/Downloads/MySQL-9.1/mysql-9.1.0-winx64.zip"),
        new("mariadb", "mariadb-11.8.9", "MariaDB 11.8.9 LTS (Resmi x64)", "https://downloads.mariadb.org/rest-api/mariadb/11.8.9/mariadb-11.8.9-winx64.zip"),
        new("mariadb", "mariadb-11.4.13", "MariaDB 11.4.13 LTS (Resmi x64)", "https://downloads.mariadb.org/rest-api/mariadb/11.4.13/mariadb-11.4.13-winx64.zip"),
        new("mariadb", "mariadb-10.11.19", "MariaDB 10.11.19 LTS (Resmi x64)", "https://downloads.mariadb.org/rest-api/mariadb/10.11.19/mariadb-10.11.19-winx64.zip"),
        new("mariadb", "mariadb-10.6.28", "MariaDB 10.6.28 LTS (Resmi x64)", "https://downloads.mariadb.org/rest-api/mariadb/10.6.28/mariadb-10.6.28-winx64.zip")
    ];

    public async Task<(bool Success, string Message, string InstalledDirectory)> DownloadAndInstallVersionPresetAsync(
        DownloadableVersionPreset preset,
        string runtimeBasePath,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var baseDir = string.IsNullOrWhiteSpace(runtimeBasePath)
            ? DraGonPaths.DefaultRuntimesDirectory
            : runtimeBasePath;

        var zipFileName = $"{preset.FolderName}.zip";
        var tempZipPath = Path.Combine(DraGonPaths.DownloadsCacheDirectory, zipFileName);
        var targetFolder = Path.Combine(baseDir, preset.Category, preset.FolderName);
        var stagingFolder = Path.Combine(DraGonPaths.TempDirectory, $"extract_{preset.FolderName}_{Guid.NewGuid():N}");

        try
        {
            DraGonPaths.EnsureDirectoriesExist(baseDir);
            EnsureDirectoryWritable(Path.Combine(baseDir, preset.Category));

            progress?.Report((2, $"Menghubungi server resmi untuk mengunduh {preset.DisplayName}..."));
            _logger.Info("Installer", $"Mengunduh versi {preset.DisplayName} dari {preset.DownloadUrl}");

            await DownloadFileWithFallbackAsync(
                preset.Category,
                preset.FolderName,
                preset.DownloadUrl,
                tempZipPath,
                expectZip: true,
                preset.DisplayName,
                progress,
                cancellationToken);

            progress?.Report((80, $"Mengekstrak {preset.DisplayName} ke {targetFolder}..."));
            await Task.Run(() =>
            {
                Directory.CreateDirectory(stagingFolder);
                ZipFile.ExtractToDirectory(tempZipPath, stagingFolder, overwriteFiles: true);
                cancellationToken.ThrowIfCancellationRequested();

                var subDirs = Directory.GetDirectories(stagingFolder);
                var rootFiles = Directory.GetFiles(stagingFolder);
                var sourceCopyRoot = (subDirs.Length == 1 && rootFiles.Length == 0)
                    ? subDirs[0]
                    : stagingFolder;

                Directory.CreateDirectory(targetFolder);
                CopyDirectoryContents(sourceCopyRoot, targetFolder);
            }, cancellationToken);

            if (string.Equals(preset.Category, "mariadb", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report((92, $"Menginisialisasi database awal untuk {preset.DisplayName}..."));
                await TryInitializeMariaDbDataDirectoryAsync(targetFolder);
            }

            progress?.Report((100, $"{preset.DisplayName} berhasil dipasang dan siap digunakan!"));
            _logger.Info("Installer", $"Versi '{preset.DisplayName}' berhasil dipasang ke: {targetFolder}");
            return (true, $"{preset.DisplayName} berhasil diunduh dan dipasang ke '{targetFolder}'.", targetFolder);
        }
        catch (OperationCanceledException)
        {
            _logger.Warn("Installer", $"Pengunduhan {preset.DisplayName} dibatalkan.");
            return (false, "Pengunduhan dibatalkan.", string.Empty);
        }
        catch (Exception ex)
        {
            _logger.Error("Installer", $"Gagal mengunduh/memasang {preset.DisplayName}.", ex);
            return (false, FormatFriendlyInstallError(preset.DisplayName, ex), string.Empty);
        }
        finally
        {
            TryDeleteFile(tempZipPath);
            TryDeleteDirectory(stagingFolder);
        }
    }

    public async Task<(bool Success, string Message)> DownloadAndInstallOfficialArchiveAsync(
        RuntimePackageInfo package,
        string runtimeBasePath,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var downloadUrl = package.EffectiveDownloadUrl;
        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            return (false, $"Paket '{package.Name}' memerlukan pemilihan versi manual di halaman unduhan resmi, lalu gunakan tombol 'Impor ZIP Resmi'.");
        }

        var baseDir = string.IsNullOrWhiteSpace(runtimeBasePath)
            ? DraGonPaths.DefaultRuntimesDirectory
            : runtimeBasePath;

        var isPhar = downloadUrl.EndsWith(".phar", StringComparison.OrdinalIgnoreCase);
        var isExe = downloadUrl.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        var ext = isPhar ? ".phar" : (isExe ? ".exe" : ".zip");
        var zipFileName = $"{package.Id}-official-{DateTime.Now:yyyyMMddHHmmss}{ext}";
        var tempZipPath = Path.Combine(DraGonPaths.DownloadsCacheDirectory, zipFileName);

        try
        {
            DraGonPaths.EnsureDirectoriesExist(baseDir);
            EnsureDirectoryWritable(Path.Combine(baseDir, package.ExpectedRelativeDir));

            var targetVerName = package.SelectedDownloadVersion?.DisplayName ?? package.RecommendedVersion;
            progress?.Report((2, $"Menghubungi server resmi untuk mengunduh {package.Name} ({targetVerName})..."));
            _logger.Info("Installer", $"Mengunduh paket resmi {package.Name} ({targetVerName}) dari {downloadUrl}");

            await DownloadFileWithFallbackAsync(
                package.Id,
                package.SelectedDownloadVersion?.VersionNumber ?? package.RecommendedVersion,
                downloadUrl,
                tempZipPath,
                expectZip: !isPhar && !isExe,
                $"{package.Name} ({targetVerName})",
                progress,
                cancellationToken);

            if (isPhar || isExe)
            {
                var targetSub = package.SelectedDownloadVersion?.TargetSubFolder;
                var targetFolder = !string.IsNullOrWhiteSpace(targetSub)
                    ? Path.Combine(baseDir, package.ExpectedRelativeDir, targetSub)
                    : Path.Combine(baseDir, package.ExpectedRelativeDir);

                Directory.CreateDirectory(targetFolder);

                if (isPhar)
                {
                    var destPhar = Path.Combine(targetFolder, "composer.phar");
                    File.Copy(tempZipPath, destPhar, overwrite: true);
                    var batPath = Path.Combine(targetFolder, "composer.bat");
                    var batContent = "@echo off\r\nif exist \"%~dp0..\\php\\php.exe\" (\r\n  \"%~dp0..\\php\\php.exe\" \"%~dp0composer.phar\" %*\r\n) else (\r\n  php \"%~dp0composer.phar\" %*\r\n)\r\n";
                    await File.WriteAllTextAsync(batPath, batContent, cancellationToken);
                    progress?.Report((100, "Composer selesai dipasang."));
                    _logger.Info("Installer", $"Composer berhasil dipasang di {targetFolder}");
                    return (true, $"Paket '{package.Name}' ({targetVerName}) berhasil dipasang ke '{targetFolder}'.");
                }

                var exeName = string.IsNullOrWhiteSpace(package.ExecutableFileName)
                    ? $"{package.Id}.exe"
                    : Path.GetFileName(package.ExecutableFileName);
                var destExe = Path.Combine(targetFolder, exeName);
                File.Copy(tempZipPath, destExe, overwrite: true);
                progress?.Report((100, $"{package.Name} selesai dipasang."));
                _logger.Info("Installer", $"{package.Name} berhasil dipasang di {destExe}");
                return (true, $"Paket '{package.Name}' ({targetVerName}) berhasil dipasang ke '{targetFolder}'.");
            }

            return await ImportOfficialZipArchiveAsync(package, tempZipPath, baseDir, progress, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.Warn("Installer", $"Pengunduhan paket {package.Name} dibatalkan oleh pengguna.");
            return (false, "Pengunduhan dibatalkan.");
        }
        catch (Exception ex)
        {
            _logger.Error("Installer", $"Gagal mengunduh paket {package.Name} dari sumber resmi.", ex);
            return (false, $"{FormatFriendlyInstallError(package.Name, ex)} Anda juga dapat mengunduh melalui browser lalu klik 'Impor ZIP'.");
        }
        finally
        {
            TryDeleteFile(tempZipPath);
        }
    }

    public async Task<(bool Success, string Message)> ImportOfficialZipArchiveAsync(
        RuntimePackageInfo package,
        string zipFilePath,
        string runtimeBasePath,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(zipFilePath) || !File.Exists(zipFilePath))
        {
            return (false, "File arsip ZIP tidak ditemukan.");
        }

        if (!IsValidZipFile(zipFilePath))
        {
            return (false, "File yang dipilih bukan arsip ZIP yang valid atau rusak.");
        }

        var baseDir = string.IsNullOrWhiteSpace(runtimeBasePath)
            ? DraGonPaths.DefaultRuntimesDirectory
            : runtimeBasePath;

        var targetSub = package.SelectedDownloadVersion?.TargetSubFolder;
        var targetFolder = !string.IsNullOrWhiteSpace(targetSub)
            ? Path.Combine(baseDir, package.ExpectedRelativeDir, targetSub)
            : Path.Combine(baseDir, package.ExpectedRelativeDir);

        // If target folder already has binaries and no subfolder was explicitly set, generate versioned slot name
        if (string.IsNullOrWhiteSpace(targetSub) && Directory.Exists(targetFolder) && Directory.EnumerateFileSystemEntries(targetFolder).Any())
        {
            var archiveSlotName = Path.GetFileNameWithoutExtension(zipFilePath);
            targetFolder = Path.Combine(targetFolder, archiveSlotName);
        }

        var stagingFolder = Path.Combine(DraGonPaths.TempDirectory, $"extract_{package.Id}_{Guid.NewGuid():N}");

        try
        {
            DraGonPaths.EnsureDirectoriesExist(baseDir);
            EnsureDirectoryWritable(Path.Combine(baseDir, package.ExpectedRelativeDir));
            progress?.Report((80, "Mengekstrak arsip ZIP ke folder staging..."));

            await Task.Run(() =>
            {
                Directory.CreateDirectory(stagingFolder);
                ZipFile.ExtractToDirectory(zipFilePath, stagingFolder, overwriteFiles: true);

                cancellationToken.ThrowIfCancellationRequested();

                // Check if the ZIP contains a single root wrapper directory (e.g. nginx-1.26.2\*)
                var subDirs = Directory.GetDirectories(stagingFolder);
                var rootFiles = Directory.GetFiles(stagingFolder);
                var sourceCopyRoot = (subDirs.Length == 1 && rootFiles.Length == 0)
                    ? subDirs[0]
                    : stagingFolder;

                Directory.CreateDirectory(targetFolder);
                CopyDirectoryContents(sourceCopyRoot, targetFolder);
            }, cancellationToken);

            // Post-install configurations
            if (string.Equals(package.Id, "mariadb", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report((92, "Memeriksa inisialisasi folder data MariaDB..."));
                await TryInitializeMariaDbDataDirectoryAsync(targetFolder);
            }
            else if (string.Equals(package.Id, "phpmyadmin", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report((94, "Menyiapkan konfigurasi otomatis phpMyAdmin (config.inc.php)..."));
                ServerConfigGenerator.EnsurePhpMyAdminConfigured(targetFolder);
            }
            else if (string.Equals(package.Id, "python", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report((94, "Menyiapkan konfigurasi integrasi Python..."));
                EnsurePythonConfigured(targetFolder);
            }
            else if (string.Equals(package.Id, "heidisql", StringComparison.OrdinalIgnoreCase))
            {
                EnsureHeidiSqlConfigured(targetFolder);
            }

            progress?.Report((100, "Selesai dipasang."));
            _logger.Info("Installer", $"Paket runtime '{package.Name}' berhasil diekstrak ke: {targetFolder}");
            return (true, $"Paket '{package.Name}' berhasil dipasang ke '{targetFolder}'.");
        }
        catch (Exception ex)
        {
            _logger.Error("Installer", $"Gagal mengekstrak arsip ZIP untuk {package.Name}.", ex);
            return (false, $"Gagal mengekstrak arsip ZIP: {ex.Message}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingFolder))
                {
                    Directory.Delete(stagingFolder, recursive: true);
                }
            }
            catch
            {
                // Ignore staging cleanup error
            }
        }
    }

    public async Task<(bool Success, string Message)> TryInitializeMariaDbDataDirectoryAsync(string mariaDbFolder)
    {
        if (!Directory.Exists(mariaDbFolder))
        {
            return (false, "Folder runtime MariaDB belum tersedia.");
        }

        var dataDir = Path.Combine(mariaDbFolder, "data");
        if (Directory.Exists(dataDir) && Directory.EnumerateFileSystemEntries(dataDir).Any())
        {
            return (true, "Folder data MariaDB sudah terinisialisasi.");
        }

        var installDbExe = RuntimePackageCatalogService.FindExecutableInRuntimeFolder(
            mariaDbFolder,
            @"bin\mysql_install_db.exe");

        var mysqldExe = RuntimePackageCatalogService.FindExecutableInRuntimeFolder(
            mariaDbFolder,
            @"bin\mysqld.exe");

        if ((string.IsNullOrWhiteSpace(installDbExe) || !File.Exists(installDbExe)) &&
            (string.IsNullOrWhiteSpace(mysqldExe) || !File.Exists(mysqldExe)))
        {
            return (false, "Executable 'bin\\mysql_install_db.exe' (MariaDB) atau 'bin\\mysqld.exe' (MySQL) belum ditemukan.");
        }

        var primaryExe = !string.IsNullOrWhiteSpace(installDbExe) && File.Exists(installDbExe) ? installDbExe : mysqldExe!;
        var isMariaDbInstaller = string.Equals(Path.GetFileName(primaryExe), "mysql_install_db.exe", StringComparison.OrdinalIgnoreCase);
        var binDir = Path.GetDirectoryName(primaryExe)!;
        var rootDir = Directory.GetParent(binDir)?.FullName ?? mariaDbFolder;
        var targetDataDir = Path.Combine(rootDir, "data");

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = primaryExe,
                WorkingDirectory = rootDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            if (isMariaDbInstaller)
            {
                psi.ArgumentList.Add($"--datadir={targetDataDir}");
            }
            else
            {
                // MySQL 8.x / 8.4 initialization without root password
                psi.ArgumentList.Add("--initialize-insecure");
                psi.ArgumentList.Add($"-- basedir={rootDir}".Replace("-- basedir=", "--basedir="));
                psi.ArgumentList.Add($"--datadir={targetDataDir}");
            }

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return (false, "Gagal memulai proses mysql_install_db.exe.");
            }

            await proc.WaitForExitAsync();
            if (proc.ExitCode == 0)
            {
                _logger.Info("MariaDB", $"Folder data MariaDB berhasil diinisialisasi di {targetDataDir}.");
                return (true, $"Database awal MariaDB berhasil diinisialisasi di '{targetDataDir}'.");
            }

            var err = await proc.StandardError.ReadToEndAsync();
            return (false, $"mysql_install_db selesai dengan kode {proc.ExitCode}: {err}");
        }
        catch (Exception ex)
        {
            _logger.Error("MariaDB", "Gagal menginisialisasi folder data MariaDB.", ex);
            return (false, $"Gagal menginisialisasi data MariaDB: {ex.Message}");
        }
    }

    private static void CopyDirectoryContents(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            var destSubDir = Path.Combine(destinationDir, Path.GetFileName(dir));
            CopyDirectoryContents(dir, destSubDir);
        }
    }

    private static void EnsurePythonConfigured(string pythonFolder)
    {
        try
        {
            // Enable 'import site' in python*._pth if present so pip and external modules can be loaded
            foreach (var pthFile in Directory.GetFiles(pythonFolder, "*._pth"))
            {
                var content = File.ReadAllText(pthFile);
                if (content.Contains("#import site"))
                {
                    content = content.Replace("#import site", "import site");
                    File.WriteAllText(pthFile, content);
                }
            }
        }
        catch
        {
            // Ignore minor pth configuration error
        }
    }

    private static void EnsureHeidiSqlConfigured(string heidiFolder)
    {
        try
        {
            // Ensure portable_settings.txt exists so HeidiSQL operates portably within its runtime folder
            var settingsFile = Path.Combine(heidiFolder, "portable_settings.txt");
            if (!File.Exists(settingsFile))
            {
                File.WriteAllText(settingsFile, string.Empty);
            }
        }
        catch
        {
            // Ignore portable marker creation error
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
            UseProxy = true,
            DefaultProxyCredentials = CredentialCache.DefaultCredentials,
            ConnectTimeout = TimeSpan.FromSeconds(25),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(15)
        };
        // Browser-compatible User-Agent prevents bot-block HTML responses on Apache Lounge and CDNs.
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
        return client;
    }

    private async Task DownloadFileWithFallbackAsync(
        string packageId,
        string versionHint,
        string primaryUrl,
        string destinationPath,
        bool expectZip,
        string displayLabel,
        IProgress<(double Percent, string Status)>? progress,
        CancellationToken cancellationToken)
    {
        var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Exception? lastError = null;

        if (await TryDownloadSingleUrlAsync(primaryUrl, destinationPath, expectZip, displayLabel, progress, cancellationToken)
            is { Success: true })
        {
            return;
        }
        else
        {
            attempted.Add(primaryUrl);
        }

        var fallbackUrls = await ResolveFallbackUrlsAsync(packageId, versionHint, primaryUrl, cancellationToken);
        foreach (var fallbackUrl in fallbackUrls)
        {
            if (string.IsNullOrWhiteSpace(fallbackUrl) || !attempted.Add(fallbackUrl))
            {
                continue;
            }

            progress?.Report((5, $"URL utama tidak tersedia, mencoba sumber resmi alternatif untuk {displayLabel}..."));
            _logger.Warn("Installer", $"Mencoba URL fallback untuk {displayLabel}: {fallbackUrl}");

            var result = await TryDownloadSingleUrlAsync(fallbackUrl, destinationPath, expectZip, displayLabel, progress, cancellationToken);
            if (result.Success)
            {
                return;
            }

            lastError = result.Error;
        }

        if (lastError is not null)
        {
            throw lastError;
        }

        throw new InvalidOperationException($"Gagal mengunduh file arsip yang valid dari server resmi ({primaryUrl}).");
    }

    private async Task<(bool Success, Exception? Error)> TryDownloadSingleUrlAsync(
        string url,
        string destinationPath,
        bool expectZip,
        string displayLabel,
        IProgress<(double Percent, string Status)>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (url.Contains("apachelounge.com", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Referrer = new Uri(ApacheLoungeDownloadPageUrl);
            }

            using var response = await SharedHttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return (false, new HttpRequestException(
                    $"Server mengembalikan status {(int)response.StatusCode} ({response.ReasonPhrase}) untuk {url}.",
                    null,
                    response.StatusCode));
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (expectZip && mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
            {
                return (false, new InvalidDataException(
                    $"Server mengembalikan halaman {mediaType} (bukan file ZIP) untuk {url}."));
            }

            var totalBytes = response.Content.Headers.ContentLength ?? -1L;
            await using (var networkStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await networkStream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    totalRead += bytesRead;

                    if (totalBytes > 0)
                    {
                        var pct = Math.Clamp((double)totalRead / totalBytes * 75.0, 2.0, 75.0);
                        var mbRead = totalRead / (1024.0 * 1024.0);
                        var mbTotal = totalBytes / (1024.0 * 1024.0);
                        progress?.Report((pct, $"Mengunduh {displayLabel}: {mbRead:F1} MB / {mbTotal:F1} MB..."));
                    }
                    else
                    {
                        var mbRead = totalRead / (1024.0 * 1024.0);
                        progress?.Report((40, $"Mengunduh {displayLabel}: {mbRead:F1} MB..."));
                    }
                }
            }

            if (expectZip && !IsValidZipFile(destinationPath))
            {
                TryDeleteFile(destinationPath);
                return (false, new InvalidDataException(
                    $"File yang diunduh dari {url} bukan arsip ZIP yang valid (kemungkinan diblokir proxy/firewall atau URL rilis berubah)."));
            }

            return (true, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            TryDeleteFile(destinationPath);
            return (false, ex);
        }
    }

    private async Task<List<string>> ResolveFallbackUrlsAsync(
        string packageId,
        string versionHint,
        string primaryUrl,
        CancellationToken cancellationToken)
    {
        var fallbacks = new List<string>();

        if (string.Equals(packageId, "php", StringComparison.OrdinalIgnoreCase) ||
            primaryUrl.Contains("windows.php.net", StringComparison.OrdinalIgnoreCase))
        {
            var archiveFallback = BuildPhpArchiveFallbackUrl(primaryUrl);
            if (!string.IsNullOrWhiteSpace(archiveFallback))
            {
                fallbacks.Add(archiveFallback);
            }

            try
            {
                var json = await SharedHttpClient.GetStringAsync(PhpReleasesJsonUrl, cancellationToken);
                var resolved = ResolvePhpZipUrlFromReleasesJson(json, versionHint, primaryUrl);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    fallbacks.Add(resolved);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("Installer", $"Gagal memeriksa releases.json PHP: {ex.Message}");
            }
        }
        else if (string.Equals(packageId, "apache", StringComparison.OrdinalIgnoreCase) ||
                 primaryUrl.Contains("apachelounge.com", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var html = await SharedHttpClient.GetStringAsync(ApacheLoungeDownloadPageUrl, cancellationToken);
                var resolved = ExtractApacheWin64ZipUrlFromHtml(html);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    fallbacks.Add(resolved);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("Installer", $"Gagal memeriksa halaman unduhan Apache Lounge: {ex.Message}");
            }
        }

        return fallbacks;
    }

    internal static string? BuildPhpArchiveFallbackUrl(string primaryUrl)
    {
        const string releasesSegment = "/downloads/releases/";
        const string archivesSegment = "/downloads/releases/archives/";

        if (!primaryUrl.Contains("windows.php.net", StringComparison.OrdinalIgnoreCase) ||
            primaryUrl.Contains(archivesSegment, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var idx = primaryUrl.IndexOf(releasesSegment, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        return string.Concat(
            primaryUrl.AsSpan(0, idx),
            archivesSegment,
            primaryUrl.AsSpan(idx + releasesSegment.Length));
    }

    internal static string? ResolvePhpZipUrlFromReleasesJson(string json, string versionHint, string primaryUrl)
    {
        var branchMatch = MajorMinorRegex().Match(versionHint);
        if (!branchMatch.Success)
        {
            branchMatch = MajorMinorRegex().Match(primaryUrl);
        }

        if (!branchMatch.Success)
        {
            return null;
        }

        var branch = branchMatch.Value;
        var preferNts = primaryUrl.Contains("-nts-", StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty(branch, out var branchElem) || branchElem.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var preferredPrefix = preferNts ? "nts-" : "ts-";
        string? fallbackPath = null;

        foreach (var prop in branchElem.EnumerateObject())
        {
            if (!prop.Name.EndsWith("-x64", StringComparison.OrdinalIgnoreCase) ||
                prop.Value.ValueKind != JsonValueKind.Object ||
                !prop.Value.TryGetProperty("zip", out var zipObj) ||
                !zipObj.TryGetProperty("path", out var pathProp))
            {
                continue;
            }

            var fileName = pathProp.GetString();
            if (string.IsNullOrWhiteSpace(fileName))
            {
                continue;
            }

            if (prop.Name.StartsWith(preferredPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return $"https://windows.php.net/downloads/releases/{fileName}";
            }

            fallbackPath ??= $"https://windows.php.net/downloads/releases/{fileName}";
        }

        return fallbackPath;
    }

    internal static string? ExtractApacheWin64ZipUrlFromHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var match = ApacheWin64ZipRegex().Match(html);
        if (!match.Success)
        {
            return null;
        }

        var relativePath = match.Value;
        if (relativePath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            return relativePath;
        }

        return $"https://www.apachelounge.com{relativePath}";
    }

    internal static bool IsValidZipFile(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length < 22)
            {
                return false;
            }

            Span<byte> header = stackalloc byte[4];
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var read = fs.Read(header);
            return read >= 4 && header[0] == 0x50 && header[1] == 0x4B;
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureDirectoryWritable(string directoryPath)
    {
        Directory.CreateDirectory(directoryPath);
        var probeFile = Path.Combine(directoryPath, $".dragon-write-test-{Guid.NewGuid():N}.tmp");
        try
        {
            using (File.Create(probeFile))
            {
            }
        }
        finally
        {
            TryDeleteFile(probeFile);
        }
    }

    private static string FormatFriendlyInstallError(string packageName, Exception ex)
    {
        if (ex is UnauthorizedAccessException)
        {
            return $"Akses ditolak saat memasang {packageName}. Ubah Folder Runtime di Pengaturan ke lokasi yang dapat ditulis (misalnya %LocalAppData%\\DraGon\\runtimes) atau jalankan DraGon sebagai Administrator.";
        }

        if (ex is HttpRequestException)
        {
            return $"Gagal mengunduh {packageName} ({ex.Message}). Periksa koneksi internet, proxy/firewall, atau antivirus di komputer ini.";
        }

        if (ex is TaskCanceledException)
        {
            return $"Koneksi timeout saat mengunduh {packageName}. Periksa stabilitas internet atau firewall lalu coba lagi.";
        }

        return $"Gagal memasang {packageName}: {ex.Message}";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    [GeneratedRegex(@"\d+\.\d+", RegexOptions.CultureInvariant)]
    private static partial Regex MajorMinorRegex();

    [GeneratedRegex(@"/download/[^""'<>]+httpd-2\.4\.[^""'<>]+Win64[^""'<>]*\.zip", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApacheWin64ZipRegex();
}
