using System.IO.Compression;
using DraGon.Core.Models;
using DraGon.Core.Services;
using Xunit;

namespace DraGon.Tests;

public sealed class RuntimeInstallerTests
{
    [Fact]
    public void BuildPhpArchiveFallbackUrl_InsertsArchivesSegment()
    {
        var url = "https://windows.php.net/downloads/releases/php-8.3.16-Win32-vs16-x64.zip";
        var fallback = RuntimeInstallerService.BuildPhpArchiveFallbackUrl(url);

        Assert.Equal("https://windows.php.net/downloads/releases/archives/php-8.3.16-Win32-vs16-x64.zip", fallback);
    }

    [Fact]
    public void BuildPhpArchiveFallbackUrl_ReturnsNullWhenAlreadyArchive()
    {
        var url = "https://windows.php.net/downloads/releases/archives/php-8.1.34-Win32-vs16-x64.zip";
        Assert.Null(RuntimeInstallerService.BuildPhpArchiveFallbackUrl(url));
    }

    [Fact]
    public void ResolvePhpZipUrlFromReleasesJson_ResolvesLatestBranchZip()
    {
        const string sampleJson = """
        {
          "8.3": {
            "version": "8.3.38",
            "ts-vs16-x64": { "zip": { "path": "php-8.3.38-Win32-vs16-x64.zip" } },
            "nts-vs16-x64": { "zip": { "path": "php-8.3.38-nts-Win32-vs16-x64.zip" } }
          }
        }
        """;

        var tsUrl = RuntimeInstallerService.ResolvePhpZipUrlFromReleasesJson(
            sampleJson,
            "8.3",
            "https://windows.php.net/downloads/releases/php-8.3.16-Win32-vs16-x64.zip");
        var ntsUrl = RuntimeInstallerService.ResolvePhpZipUrlFromReleasesJson(
            sampleJson,
            "8.3",
            "https://windows.php.net/downloads/releases/php-8.3.16-nts-Win32-vs16-x64.zip");

        Assert.Equal("https://windows.php.net/downloads/releases/php-8.3.38-Win32-vs16-x64.zip", tsUrl);
        Assert.Equal("https://windows.php.net/downloads/releases/php-8.3.38-nts-Win32-vs16-x64.zip", ntsUrl);
    }

    [Fact]
    public void ExtractApacheWin64ZipUrlFromHtml_FindsCurrentWin64Binary()
    {
        const string html = """
        <a href="/download/VS18/binaries/httpd-2.4.72-261209-Win64-VS18.zip">httpd-2.4.72-261209-Win64-VS18.zip</a>
        """;

        var resolved = RuntimeInstallerService.ExtractApacheWin64ZipUrlFromHtml(html);

        Assert.Equal("https://www.apachelounge.com/download/VS18/binaries/httpd-2.4.72-261209-Win64-VS18.zip", resolved);
    }

    [Fact]
    public void IsValidZipFile_RejectsHtmlAndAcceptsValidZip()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "DraGonZipTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            var fakeZip = Path.Combine(tempRoot, "fake.zip");
            File.WriteAllText(fakeZip, "<!DOCTYPE html><html><body>Not Found</body></html>");
            Assert.False(RuntimeInstallerService.IsValidZipFile(fakeZip));

            var realZip = Path.Combine(tempRoot, "real.zip");
            using (var archive = ZipFile.Open(realZip, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("test.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("ok");
            }

            Assert.True(RuntimeInstallerService.IsValidZipFile(realZip));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ImportOfficialZipArchiveAsync_RejectsInvalidZipWithClearMessage()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "DraGonImportTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            var fakeZip = Path.Combine(tempRoot, "apache.zip");
            File.WriteAllText(fakeZip, "<html><body>Blocked</body></html>");

            var installer = new RuntimeInstallerService(new AppLogger());
            var pkg = new RuntimePackageInfo
            {
                Id = "apache",
                Name = "Apache HTTP Server",
                ExpectedRelativeDir = "apache",
                ExecutableFileName = @"bin\httpd.exe"
            };

            var (ok, msg) = await installer.ImportOfficialZipArchiveAsync(pkg, fakeZip, tempRoot);

            Assert.False(ok);
            Assert.Contains("bukan arsip ZIP yang valid", msg, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
