using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Packages;
using EnvStackUI.Core.Updates;

namespace EnvStackUI.Core.Tests;

public sealed class PackagesAndUpdaterTests
{
    [Fact]
    public void PackageCatalogParsers_ParseOfficialFixturesCorrectly()
    {
        // Node.js
        var nodeJson = """[{"version":"v22.12.0","lts":"Jod","files":["win-x64-zip"]},{"version":"v23.5.0","lts":false,"files":["win-x64-zip"]}]""";
        var nodes = PackageCatalogService.ParseNodeIndexJson(nodeJson);
        Assert.Equal(2, nodes.Count);
        Assert.Contains("lts", nodes[0].Tags);
        Assert.Contains("current", nodes[1].Tags);

        // PHP
        var phpJson = """{"8.4":{"version":"8.4.4","nts-vs17-x64":{"zip":{"path":"php-8.4.4-nts-Win32-vs17-x64.zip","size":33554432}},"ts-vs17-x64":{"zip":{"path":"php-8.4.4-Win32-vs17-x64.zip","size":34603008}}}}""";
        var phps = PackageCatalogService.ParsePhpReleasesJson(phpJson);
        Assert.Equal(2, phps.Count);
        Assert.Contains(phps, p => p.Variant == "NTS");
        Assert.Contains(phps, p => p.Variant == "TS");

        // Nginx
        var nginxHtml = """<a href="/download/nginx-1.27.3.zip">nginx/Windows-1.27.3</a><a href="/download/nginx-1.26.2.zip">nginx/Windows-1.26.2</a>""";
        var nginxs = PackageCatalogService.ParseNginxHtml(nginxHtml);
        Assert.Equal(2, nginxs.Count);
        Assert.Equal("Mainline", nginxs[0].Variant);
        Assert.Equal("Stable", nginxs[1].Variant);

        // Apache
        var apacheHtml = """<a href="/download/VS17/binaries/httpd-2.4.62-240904-win64-VS17.zip">httpd</a>""";
        var apaches = PackageCatalogService.ParseApacheHtml(apacheHtml);
        Assert.Single(apaches);
        Assert.Equal("2.4.62", apaches[0].Version);

        // PortableGit (.7z.exe)
        var gitJson = """[{"tag_name":"v2.48.1.windows.1","prerelease":false,"assets":[{"name":"PortableGit-2.48.1-64-bit.7z.exe","browser_download_url":"https://example.test/PortableGit.7z.exe","size":52428800}]}]""";
        var gits = PackageCatalogService.ParseGitReleasesJson(gitJson);
        Assert.Single(gits);
        Assert.Equal("7z-sfx", gits[0].ArchiveType);
        Assert.Equal("2.48.1", gits[0].Version);

        // Mailpit & Adminer & Composer
        var mailpitJson = """[{"tag_name":"v1.22.0","prerelease":false,"assets":[{"name":"mailpit-windows-amd64.zip","browser_download_url":"https://example.test/mailpit.zip","size":10485760}]}]""";
        Assert.Single(PackageCatalogService.ParseMailpitReleasesJson(mailpitJson));

        var adminerJson = """{"tag_name":"v5.1.0","assets":[{"name":"adminer-5.1.0.php","browser_download_url":"https://example.test/adminer.php","size":512000}]}""";
        Assert.Single(PackageCatalogService.ParseAdminerReleaseJson(adminerJson));

        Assert.Equal(2, PackageCatalogService.GetComposerVersions().Count);
    }

    [Fact]
    public void ArchiveExtractor_UnwrapsApacheLoungeZip_RejectsZipSlip_AndExtractsTarGz()
    {
        using var tmp = new TestTempRoot();

        // 1. Apache Lounge zip dengan ReadMe.txt di root + folder Apache24/
        var zipPath = Path.Combine(tmp.RootDir, "httpd.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "ReadMe.txt", "apache readme");
            WriteZipEntry(archive, "Apache24/bin/httpd.exe", "fake-httpd");
            WriteZipEntry(archive, "Apache24/conf/httpd.conf", "Listen 80");
            WriteZipEntry(archive, "../evil.txt", "zip-slip-attempt");
        }

        var zipDest = Path.Combine(tmp.RootDir, "out_apache");
        ArchiveExtractor.ExtractZipFlattened(zipPath, zipDest);

        Assert.True(File.Exists(Path.Combine(zipDest, "bin", "httpd.exe")));
        Assert.True(File.Exists(Path.Combine(zipDest, "conf", "httpd.conf")));
        Assert.False(File.Exists(Path.Combine(tmp.RootDir, "evil.txt")));

        // 2. .tar.gz dengan single top wrapper folder
        var tgzPath = Path.Combine(tmp.RootDir, "sample.tar.gz");
        using (var fs = File.Create(tgzPath))
        using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
        using (var tar = new TarWriter(gz, TarEntryFormat.Pax))
        {
            var entry = new PaxTarEntry(TarEntryType.RegularFile, "python-3.13/python.exe")
            {
                DataStream = new MemoryStream(Encoding.ASCII.GetBytes("fake-python"))
            };
            tar.WriteEntry(entry);
        }

        var tgzDest = Path.Combine(tmp.RootDir, "out_py");
        ArchiveExtractor.ExtractTarGzFlattened(tgzPath, tgzDest);
        Assert.True(File.Exists(Path.Combine(tgzDest, "python.exe")));

        // 3. 7z SFX payload offset detection + cleanup on corrupt payload
        var fakeSfx = Path.Combine(tmp.RootDir, "fake.7z.exe");
        var stub = Encoding.ASCII.GetBytes("MZ-stub-padding;!@InstallEnd@!");
        var sig7z = new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04 };
        File.WriteAllBytes(fakeSfx, [.. stub, .. sig7z]);
        using (var s = File.OpenRead(fakeSfx))
        {
            Assert.Equal(stub.Length, ArchiveExtractor.Find7zPayloadOffset(s));
        }

        var badDest = Path.Combine(tmp.RootDir, "out_bad_7z");
        Assert.ThrowsAny<Exception>(() => ArchiveExtractor.Extract7zSfx(fakeSfx, badDest));
        Assert.False(Directory.Exists(badDest));
    }

    [Fact]
    public void PackageInstaller_Uninstall_BlocksPathTraversal()
    {
        using var tmp = new TestTempRoot();
        Assert.Throws<ArgumentException>(() => PackageInstaller.UninstallPackage(tmp.Paths, "php", "..\\etc"));
        Assert.Throws<ArgumentException>(() => PackageInstaller.UninstallPackage(tmp.Paths, "php", "a/b"));
    }

    [Fact]
    public void GitHubUpdateService_SemVerHashChecksumPeAndAtomicSwap()
    {
        using var tmp = new TestTempRoot();

        Assert.True(GitHubUpdateService.CompareVersions("2.0.0", "v2.0.1"));
        Assert.False(GitHubUpdateService.CompareVersions("2.0.0", "v2.0.0"));
        Assert.False(GitHubUpdateService.CompareVersions("2.1.0", "v2.0.9"));

        var fileA = Path.Combine(tmp.RootDir, "EnvStackUI.exe");
        var fileNew = Path.Combine(tmp.RootDir, "EnvStackUI.new.exe");

        var peA = new byte[1024];
        peA[0] = (byte)'M';
        peA[1] = (byte)'Z';
        File.WriteAllBytes(fileA, peA);

        var peNew = new byte[2048];
        peNew[0] = (byte)'M';
        peNew[1] = (byte)'Z';
        peNew[10] = 0x42;
        File.WriteAllBytes(fileNew, peNew);

        var hash = GitHubUpdateService.ComputeSha256File(fileNew);
        Assert.Equal(64, hash.Length);
        var parsedHash = GitHubUpdateService.ParseChecksumForAsset($"{hash}  EnvStackUI.exe\n", "EnvStackUI.exe");
        Assert.Equal(hash, parsedHash);

        GitHubUpdateService.ValidatePeExecutable(fileNew, minBytes: 100);
        Assert.Throws<InvalidDataException>(() => GitHubUpdateService.ValidatePeExecutable(fileNew, minBytes: 99999));

        var backup = GitHubUpdateService.SwapExecutableFiles(fileA, fileNew);
        Assert.True(File.Exists(backup));
        Assert.Equal(2048, new FileInfo(fileA).Length);
        Assert.Equal(1024, new FileInfo(backup).Length);
    }

    [Fact]
    public async Task GitHubUpdateService_DownloadAndStageUpdate_IsFailClosedOnMissingOrBadChecksum()
    {
        using var tmp = new TestTempRoot();
        var validPe = new byte[1_050_000];
        validPe[0] = (byte)'M';
        validPe[1] = (byte)'Z';
        var pePath = Path.Combine(tmp.RootDir, "ref.exe");
        File.WriteAllBytes(pePath, validPe);
        var validHash = GitHubUpdateService.ComputeSha256File(pePath);

        const string binUrl = "https://example.test/EnvStackUI.exe";
        const string csOkUrl = "https://example.test/EnvStackUI.exe.sha256";
        const string csMissingUrl = "https://example.test/missing.sha256";
        const string csWrongUrl = "https://example.test/wrong.sha256";

        using var http = new HttpClient(new StubHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url == binUrl)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validPe) };
            if (url == csOkUrl)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{validHash}  EnvStackUI.exe\n") };
            if (url == csWrongUrl)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{new string('0', 64)}  EnvStackUI.exe\n") };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var updater = new GitHubUpdateService(http);
        var stagedExpected = Path.Combine(tmp.Paths.TmpUpdates, "EnvStackUI.new.exe");

        // 1. Checksum URL kosong -> tolak (fail-closed)
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            updater.DownloadAndStageUpdateAsync(tmp.Paths, binUrl, "EnvStackUI.exe", checksumUrl: null));
        Assert.False(File.Exists(stagedExpected));

        // 2. Checksum URL 404 -> tolak & bersihkan binary parsial
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            updater.DownloadAndStageUpdateAsync(tmp.Paths, binUrl, "EnvStackUI.exe", csMissingUrl));
        Assert.False(File.Exists(stagedExpected));

        // 3. Checksum tidak cocok -> tolak & bersihkan binary
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            updater.DownloadAndStageUpdateAsync(tmp.Paths, binUrl, "EnvStackUI.exe", csWrongUrl));
        Assert.False(File.Exists(stagedExpected));

        // 4. Checksum valid + PE valid -> sukses
        var staged = await updater.DownloadAndStageUpdateAsync(tmp.Paths, binUrl, "EnvStackUI.exe", csOkUrl);
        Assert.Equal(stagedExpected, staged);
        Assert.True(File.Exists(staged));
    }

    [Fact]
    public async Task PackageInstaller_InstallCustomArchive_CopiesLocalAdminerPhpDirectly()
    {
        using var tmp = new TestTempRoot();
        var cfg = ConfigStore.LoadConfig(tmp.Paths);
        var localPhp = Path.Combine(tmp.RootDir, "adminer-5.2.0.php");
        File.WriteAllText(localPhp, "<?php echo 'adminer-ok';");

        var installer = new PackageInstaller(new PackageCatalogService());
        var resultDir = await installer.InstallCustomArchiveAsync(
            tmp.Paths, cfg, "adminer", "5.2.0", localPhp, isLocalFile: true);

        Assert.Equal(tmp.Paths.UsrAdminer, resultDir);
        Assert.Equal("<?php echo 'adminer-ok';", File.ReadAllText(Path.Combine(tmp.Paths.UsrAdminer, "index.php")));
        Assert.True(File.Exists(Path.Combine(tmp.Paths.UsrAdminer, "adminer.css")));
        Assert.True(File.Exists(Path.Combine(tmp.Paths.UsrAdminer, "adminer-plugins.php")));
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }

    private static void WriteZipEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var sw = new StreamWriter(entry.Open(), Encoding.UTF8);
        sw.Write(content);
    }
}
