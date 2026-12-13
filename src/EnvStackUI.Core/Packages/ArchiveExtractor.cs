using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;

namespace EnvStackUI.Core.Packages;

/// <summary>
/// Mengekstrak arsip .zip, .tar.gz/.tgz, dan .7z/.7z.exe (SFX) secara pure-managed
/// dengan sanitasi path (anti zip-slip), pelaporan progres per berkas, dan unwrap otomatis wrapper folder.
/// </summary>
public static class ArchiveExtractor
{
    static ArchiveExtractor()
    {
        // PortableGit resmi menggunakan kamus LZMA2 hingga 256 MB (melampaui default 64 MB di SharpCompress 0.50+)
        DictionarySizeLimits.Lzma = 512L * 1024 * 1024;
        DictionarySizeLimits.Lzma2 = 512L * 1024 * 1024;
    }
    private static readonly byte[] SevenZSignature = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C];
    private static readonly byte[] EndMarker = Encoding.ASCII.GetBytes(";!@InstallEnd@!");

    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".bat", ".cmd", ".com", ".phar", ".msi", ".ps1", ".py", ".php", ".so", ".pyd", ".lib"
    };

    public static string? SanitizeRelativePath(string rawPath)
    {
        var normalized = rawPath.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(normalized)) return null;

        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var clean = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (part == ".") continue;
            if (part == ".." || part.Contains(':')) return null;
            clean.Add(part);
        }

        return clean.Count == 0 ? null : string.Join('/', clean);
    }

    private static bool IsMetadataRootFile(string fileName)
    {
        var ext = Path.GetExtension(fileName.Trim());
        return !ExecutableExtensions.Contains(ext);
    }

    private static string? ResolveSingleTopWrapper(
        HashSet<string> topSubdirs,
        int nestedFileCount,
        List<string> rootFiles)
    {
        if (topSubdirs.Count == 1 &&
            nestedFileCount > 0 &&
            (rootFiles.Count == 0 || rootFiles.All(IsMetadataRootFile)))
        {
            return topSubdirs.First();
        }
        return null;
    }

    private static string? StripTopWrapper(string cleanRel, string? topWrapper)
    {
        if (topWrapper is null) return cleanRel;
        var prefix = topWrapper + "/";
        if (cleanRel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var rest = cleanRel[prefix.Length..];
            return string.IsNullOrEmpty(rest) ? null : rest;
        }
        return null;
    }

    public static void ExtractZipFlattened(string archivePath, string destDir, Action<int, int>? onProgress = null)
    {
        if (Directory.Exists(destDir))
        {
            try { Directory.Delete(destDir, recursive: true); } catch { }
        }

        try
        {
            using var zip = ZipFile.OpenRead(archivePath);

            var topSubdirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nestedFileCount = 0;
            var rootFiles = new List<string>();
            var totalFiles = 0;

            foreach (var entry in zip.Entries)
            {
                var isDir = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
                var clean = SanitizeRelativePath(entry.FullName);
                if (clean is null) continue;
                var segs = clean.Split('/');
                if (segs.Length >= 2)
                {
                    topSubdirs.Add(segs[0]);
                    if (!isDir) nestedFileCount++;
                }
                else if (isDir)
                {
                    topSubdirs.Add(segs[0]);
                }
                else
                {
                    rootFiles.Add(segs[0]);
                }
            }

            var singleTop = ResolveSingleTopWrapper(topSubdirs, nestedFileCount, rootFiles);
            foreach (var entry in zip.Entries)
            {
                var isDir = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
                if (isDir) continue;
                var clean = SanitizeRelativePath(entry.FullName);
                if (clean is null) continue;
                if (StripTopWrapper(clean, singleTop) is not null) totalFiles++;
            }

            Directory.CreateDirectory(destDir);
            var destFull = Path.GetFullPath(destDir);
            var extracted = 0;
            onProgress?.Invoke(0, totalFiles);

            foreach (var entry in zip.Entries)
            {
                var isDir = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
                var clean = SanitizeRelativePath(entry.FullName);
                if (clean is null) continue;
                var rel = StripTopWrapper(clean, singleTop);
                if (rel is null) continue;

                var outPath = Path.GetFullPath(Path.Combine(destFull, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!outPath.StartsWith(destFull, StringComparison.OrdinalIgnoreCase)) continue;

                if (isDir)
                {
                    Directory.CreateDirectory(outPath);
                }
                else
                {
                    if (Directory.Exists(outPath)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                    using var src = entry.Open();
                    using var dst = File.Create(outPath);
                    src.CopyTo(dst);
                    extracted++;
                    onProgress?.Invoke(extracted, totalFiles);
                }
            }
        }
        catch
        {
            if (Directory.Exists(destDir))
            {
                try { Directory.Delete(destDir, recursive: true); } catch { }
            }
            throw;
        }
    }

    public static void ExtractTarGzFlattened(string archivePath, string destDir, Action<int, int>? onProgress = null)
    {
        if (Directory.Exists(destDir))
        {
            try { Directory.Delete(destDir, recursive: true); } catch { }
        }

        try
        {
            var topSubdirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nestedFileCount = 0;
            var rootFiles = new List<string>();

            using (var fs = File.OpenRead(archivePath))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var reader = new TarReader(gz))
            {
                while (reader.GetNextEntry() is { } entry)
                {
                    var clean = SanitizeRelativePath(entry.Name);
                    if (clean is null) continue;
                    var segs = clean.Split('/');
                    var isDir = entry.EntryType == TarEntryType.Directory;
                    var isFile = entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile;

                    if (segs.Length >= 2)
                    {
                        topSubdirs.Add(segs[0]);
                        if (isFile) nestedFileCount++;
                    }
                    else if (isDir)
                    {
                        topSubdirs.Add(segs[0]);
                    }
                    else if (isFile)
                    {
                        rootFiles.Add(segs[0]);
                    }
                }
            }

            var singleTop = ResolveSingleTopWrapper(topSubdirs, nestedFileCount, rootFiles);
            var totalFiles = singleTop is not null ? nestedFileCount : nestedFileCount + rootFiles.Count;
            Directory.CreateDirectory(destDir);
            var destFull = Path.GetFullPath(destDir);
            var extracted = 0;
            onProgress?.Invoke(0, totalFiles);

            using (var fs = File.OpenRead(archivePath))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var reader = new TarReader(gz))
            {
                while (reader.GetNextEntry() is { } entry)
                {
                    var clean = SanitizeRelativePath(entry.Name);
                    if (clean is null) continue;
                    var rel = StripTopWrapper(clean, singleTop);
                    if (rel is null) continue;

                    var outPath = Path.GetFullPath(Path.Combine(destFull, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!outPath.StartsWith(destFull, StringComparison.OrdinalIgnoreCase)) continue;

                    if (entry.EntryType == TarEntryType.Directory)
                    {
                        Directory.CreateDirectory(outPath);
                    }
                    else if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                    {
                        if (Directory.Exists(outPath)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                        if (entry.DataStream is not null)
                        {
                            using var dst = File.Create(outPath);
                            entry.DataStream.CopyTo(dst);
                        }
                        else
                        {
                            File.WriteAllBytes(outPath, []);
                        }
                        extracted++;
                        onProgress?.Invoke(extracted, totalFiles);
                    }
                }
            }
        }
        catch
        {
            if (Directory.Exists(destDir))
            {
                try { Directory.Delete(destDir, recursive: true); } catch { }
            }
            throw;
        }
    }

    public static long Find7zPayloadOffset(Stream stream)
    {
        const int maxScan = 4 * 1024 * 1024;
        stream.Seek(0, SeekOrigin.Begin);
        var len = (int)Math.Min(maxScan, stream.Length);
        var buf = new byte[len];
        var read = 0;
        while (read < len)
        {
            var n = stream.Read(buf, read, len - read);
            if (n <= 0) break;
            read += n;
        }

        var span = buf.AsSpan(0, read);
        if (span.Length >= 6 && span[..6].SequenceEqual(SevenZSignature))
        {
            return 0;
        }

        var markerPos = span.IndexOf(EndMarker);
        if (markerPos >= 0)
        {
            var searchFrom = markerPos + EndMarker.Length;
            var rel = span[searchFrom..].IndexOf(SevenZSignature);
            if (rel >= 0)
            {
                return searchFrom + rel;
            }
        }

        for (var pos = 0; pos <= span.Length - 8; pos++)
        {
            if (span.Slice(pos, 6).SequenceEqual(SevenZSignature) &&
                span[pos + 6] == 0x00 &&
                span[pos + 7] is >= 2 and <= 6)
            {
                return pos;
            }
        }

        throw new InvalidDataException("Could not locate embedded 7z archive header.");
    }

    public static void Extract7zSfx(string archivePath, string destDir, Action<int, int>? onProgress = null)
    {
        if (Directory.Exists(destDir))
        {
            try { Directory.Delete(destDir, recursive: true); } catch { }
        }

        try
        {
            Extract7zInner(archivePath, destDir, onProgress);
        }
        catch
        {
            if (Directory.Exists(destDir))
            {
                try { Directory.Delete(destDir, recursive: true); } catch { }
            }
            throw;
        }
    }

    private static void Extract7zInner(string archivePath, string destDir, Action<int, int>? onProgress)
    {
        using var rawFile = File.OpenRead(archivePath);
        var offset = Find7zPayloadOffset(rawFile);
        using var offsetStream = new OffsetSubStream(rawFile, offset);
        using var archive = SevenZipArchive.OpenArchive(offsetStream);

        var topSubdirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nestedFileCount = 0;
        var rootFiles = new List<string>();

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Key)) continue;
            var clean = SanitizeRelativePath(entry.Key);
            if (clean is null) continue;
            var segs = clean.Split('/');
            if (segs.Length >= 2)
            {
                topSubdirs.Add(segs[0]);
                if (!entry.IsDirectory) nestedFileCount++;
            }
            else if (entry.IsDirectory)
            {
                topSubdirs.Add(segs[0]);
            }
            else
            {
                rootFiles.Add(segs[0]);
            }
        }

        var singleTop = ResolveSingleTopWrapper(topSubdirs, nestedFileCount, rootFiles);
        var totalFiles = singleTop is not null ? nestedFileCount : nestedFileCount + rootFiles.Count;
        Directory.CreateDirectory(destDir);
        var destFull = Path.GetFullPath(destDir);
        var extracted = 0;
        onProgress?.Invoke(0, totalFiles);

        using var reader = archive.ExtractAllEntries();
        while (reader.MoveToNextEntry())
        {
            var entry = reader.Entry;
            if (string.IsNullOrEmpty(entry.Key)) continue;
            var clean = SanitizeRelativePath(entry.Key);
            if (clean is null) continue;
            var rel = StripTopWrapper(clean, singleTop);
            if (rel is null) continue;

            var outPath = Path.GetFullPath(Path.Combine(destFull, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!outPath.StartsWith(destFull, StringComparison.OrdinalIgnoreCase)) continue;

            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(outPath);
            }
            else
            {
                if (Directory.Exists(outPath)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                using var entryStream = reader.OpenEntryStream();
                using var dst = File.Create(outPath);
                entryStream.CopyTo(dst);
                extracted++;
                onProgress?.Invoke(extracted, totalFiles);
            }
        }

        // Jalankan post-install.bat milik PortableGit jika ada
        var postInstall = Path.Combine(destDir, "post-install.bat");
        var gitBash = Path.Combine(destDir, "git-bash.exe");
        if (File.Exists(postInstall) && File.Exists(gitBash))
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = gitBash,
                    WorkingDirectory = destDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("--needs-console");
                psi.ArgumentList.Add("--hide");
                psi.ArgumentList.Add("--no-cd");
                psi.ArgumentList.Add("--command=post-install.bat");
                using var proc = Process.Start(psi);
                proc?.WaitForExit(30000);
            }
            catch
            {
                // Abaikan jika post-install gagal
            }
        }

        if (!Directory.EnumerateFileSystemEntries(destDir).Any())
        {
            throw new InvalidDataException($"7z archive produced no files in {destDir}.");
        }
    }

    private sealed class OffsetSubStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _baseOffset;
        private readonly long _length;
        private long _position;

        public OffsetSubStream(Stream inner, long baseOffset)
        {
            _inner = inner;
            _baseOffset = baseOffset;
            _length = Math.Max(0, inner.Length - baseOffset);
            _inner.Seek(baseOffset, SeekOrigin.Begin);
            _position = 0;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = _length - _position;
            if (remaining <= 0) return 0;
            var toRead = (int)Math.Min(count, remaining);
            if (_inner.Position != _baseOffset + _position)
            {
                _inner.Seek(_baseOffset + _position, SeekOrigin.Begin);
            }
            var n = _inner.Read(buffer, offset, toRead);
            _position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => _length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (target < 0) throw new IOException("Negative seek position.");
            _position = target;
            _inner.Seek(_baseOffset + target, SeekOrigin.Begin);
            return _position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
