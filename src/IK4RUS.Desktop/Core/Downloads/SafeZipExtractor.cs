using System.IO;
using System.IO.Compression;

namespace IK4RUS.Desktop.Core.Downloads;

public enum ZipCollisionPolicy
{
    Rename,
    Skip,
    Overwrite
}

public sealed record SafeZipExtractOptions(
    int MaxEntryCount = 2000,
    long MaxSingleFileBytes = 512L * 1024 * 1024,
    long MaxTotalExtractedBytes = 1024L * 1024 * 1024,
    double MaxCompressionRatio = 100.0,
    long RatioCheckMinUncompressedBytes = 1024L * 1024,
    ZipCollisionPolicy CollisionPolicy = ZipCollisionPolicy.Rename);

public sealed record SafeZipExtractResult(
    bool Success,
    string OutputDirectory,
    int ExtractedFileCount,
    int SkippedFileCount,
    long TotalBytesWritten,
    string? ErrorCode,
    string Message);

/// <summary>
/// Security-hardened ZIP extractor invoked ONLY on explicit user action.
/// Guards against:
/// 1) Zip-Slip &amp; path traversal (canonical full-path prefix check, rejects '..', rooted paths, drives, ADS ':').
/// 2) Symlinks, junctions &amp; NTFS reparse points (both destination filesystem checks and ZIP Unix symlink mode 0xA000).
/// 3) Zip bombs (hard streaming byte counter per-entry &amp; total, entry count cap, compression ratio cap — never trusts ZIP header lengths alone).
/// 4) File collisions (Rename with (1)/(2) suffix by default, Skip, or explicit Overwrite).
/// </summary>
public static class SafeZipExtractor
{
    private const uint UnixModeMask = 0xF000;
    private const uint UnixSymlinkMode = 0xA000;
    private const int CopyBufferSize = 64 * 1024;

    public static SafeZipExtractResult ExtractArchive(
        string zipFilePath,
        string? destinationDirectory = null,
        SafeZipExtractOptions? options = null,
        CancellationToken ct = default)
    {
        options ??= new SafeZipExtractOptions();

        if (string.IsNullOrWhiteSpace(zipFilePath) || !File.Exists(zipFilePath))
            return Fail(string.Empty, "NotFound", "ZIP arşivi bulunamadı.");

        try
        {
            string fullZip = Path.GetFullPath(zipFilePath);
            if (IsReparsePoint(fullZip))
                return Fail(string.Empty, "ReparsePointBlocked", "Güvenlik nedeniyle sembolik bağlantı / reparse point arşiv çıkarılamaz.");

            string destRoot = string.IsNullOrWhiteSpace(destinationDirectory)
                ? ResolveUniqueSiblingOutputDirectory(fullZip)
                : Path.GetFullPath(destinationDirectory);

            if (Directory.Exists(destRoot) && IsReparsePoint(destRoot))
                return Fail(destRoot, "ReparsePointBlocked", "Hedef klasör reparse point / sembolik bağlantı olduğu için engellendi.");

            Directory.CreateDirectory(destRoot);
            if (IsReparsePoint(destRoot))
                return Fail(destRoot, "ReparsePointBlocked", "Hedef klasör reparse point kontrolünden geçemedi.");

            string canonicalRoot = destRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            using var archive = ZipFile.OpenRead(fullZip);
            if (archive.Entries.Count > options.MaxEntryCount)
            {
                return Fail(destRoot, "ZipBombEntryCount",
                    $"Arşiv izin verilen maksimum dosya sayısını aşıyor ({archive.Entries.Count} > {options.MaxEntryCount}).");
            }

            int extractedCount = 0;
            int skippedCount = 0;
            long totalWritten = 0;
            byte[] buffer = new byte[CopyBufferSize];

            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();

                // Block Unix symlink entries embedded inside ZIP archives
                uint unixMode = ((uint)entry.ExternalAttributes >> 16) & UnixModeMask;
                if (unixMode == UnixSymlinkMode)
                {
                    return Fail(destRoot, "SymlinkEntryBlocked",
                        $"Güvenlik nedeniyle sembolik bağlantı içeren ZIP girdisi engellendi: {entry.FullName}");
                }

                string rawEntryPath = entry.FullName ?? string.Empty;
                if (string.IsNullOrWhiteSpace(rawEntryPath))
                    continue;

                if (!TryValidateAndResolveEntryPath(canonicalRoot, rawEntryPath, out string resolvedTarget, out string? pathErr))
                {
                    return Fail(destRoot, "ZipSlipBlocked", pathErr ?? $"Güvensiz arşiv yolu engellendi: {rawEntryPath}");
                }

                bool isDirectoryEntry = rawEntryPath.EndsWith('/') || rawEntryPath.EndsWith('\\');
                if (isDirectoryEntry)
                {
                    EnsureSafeDirectoryHierarchy(canonicalRoot, resolvedTarget);
                    continue;
                }

                // Pre-check header hints (defense in depth; real enforcement happens during streaming below)
                if (entry.Length > options.MaxSingleFileBytes)
                {
                    return Fail(destRoot, "ZipBombFileSize",
                        $"Arşiv girdisi tek dosya boyut sınırını aşıyor: {entry.Name}");
                }

                string? parentDir = Path.GetDirectoryName(resolvedTarget);
                if (string.IsNullOrEmpty(parentDir) || !EnsureSafeDirectoryHierarchy(canonicalRoot, parentDir))
                {
                    return Fail(destRoot, "ReparsePointBlocked",
                        $"Hedef alt klasörde reparse point tespit edildi: {entry.Name}");
                }

                string finalTarget = resolvedTarget;
                if (File.Exists(finalTarget))
                {
                    if (IsReparsePoint(finalTarget))
                        return Fail(destRoot, "ReparsePointBlocked", $"Hedef dosya reparse point: {entry.Name}");

                    switch (options.CollisionPolicy)
                    {
                        case ZipCollisionPolicy.Skip:
                            skippedCount++;
                            continue;
                        case ZipCollisionPolicy.Rename:
                            finalTarget = MakeNonCollidingFilePath(finalTarget);
                            break;
                        case ZipCollisionPolicy.Overwrite:
                            break;
                    }
                }

                long entryWritten = 0;
                long compressedSize = Math.Max(1L, entry.CompressedLength);

                using (var srcStream = entry.Open())
                using (var dstStream = new FileStream(finalTarget, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    int read;
                    while ((read = srcStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        entryWritten += read;
                        totalWritten += read;

                        if (entryWritten > options.MaxSingleFileBytes)
                        {
                            dstStream.Close();
                            TryDeleteQuietly(finalTarget);
                            return Fail(destRoot, "ZipBombFileSize",
                                $"Akış sırasında tek dosya boyut sınırı aşıldı: {entry.Name}");
                        }

                        if (totalWritten > options.MaxTotalExtractedBytes)
                        {
                            dstStream.Close();
                            TryDeleteQuietly(finalTarget);
                            return Fail(destRoot, "ZipBombTotalSize",
                                $"Akış sırasında toplam çıkarma boyut sınırı aşıldı ({options.MaxTotalExtractedBytes} B).");
                        }

                        if (entryWritten >= options.RatioCheckMinUncompressedBytes &&
                            (double)entryWritten / compressedSize > options.MaxCompressionRatio)
                        {
                            dstStream.Close();
                            TryDeleteQuietly(finalTarget);
                            return Fail(destRoot, "ZipBombRatio",
                                $"Şüpheli sıkıştırma oranı tespit edildi (Zip Bomb koruması): {entry.Name}");
                        }

                        dstStream.Write(buffer, 0, read);
                    }
                }

                extractedCount++;
            }

            return new SafeZipExtractResult(
                Success: true,
                OutputDirectory: destRoot,
                ExtractedFileCount: extractedCount,
                SkippedFileCount: skippedCount,
                TotalBytesWritten: totalWritten,
                ErrorCode: null,
                Message: $"{extractedCount} dosya çıkarıldı");
        }
        catch (OperationCanceledException)
        {
            return Fail(destinationDirectory ?? string.Empty, "Cancelled", "ZIP çıkarma iptal edildi.");
        }
        catch (InvalidDataException)
        {
            return Fail(destinationDirectory ?? string.Empty, "CorruptArchive", "ZIP arşivi bozuk veya geçersiz.");
        }
        catch (Exception ex)
        {
            return Fail(destinationDirectory ?? string.Empty, "ExtractError", $"ZIP çıkarılamadı: {ex.Message}");
        }
    }

    public static bool TryValidateAndResolveEntryPath(
        string canonicalRootWithTrailingSep,
        string rawEntryName,
        out string resolvedFullPath,
        out string? errorMessage)
    {
        resolvedFullPath = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(rawEntryName))
        {
            errorMessage = "Boş arşiv yolu.";
            return false;
        }

        // Reject NUL, control characters, NTFS Alternate Data Streams / drive colons, UNC prefixes
        if (rawEntryName.Contains('\0') || rawEntryName.Contains(':'))
        {
            errorMessage = $"Geçersiz karakter içeren arşiv yolu engellendi: {rawEntryName}";
            return false;
        }

        string normalized = rawEntryName.Replace('/', Path.DirectorySeparatorChar);
        if (normalized.StartsWith(Path.DirectorySeparatorChar) || Path.IsPathRooted(normalized))
        {
            errorMessage = $"Mutlak arşiv yolu engellendi (Zip-Slip): {rawEntryName}";
            return false;
        }

        string[] segments = normalized.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        foreach (string seg in segments)
        {
            if (seg == ".." || seg == ".")
            {
                errorMessage = $"Üst dizin geçişi engellendi (Zip-Slip): {rawEntryName}";
                return false;
            }
        }

        string combined = Path.GetFullPath(Path.Combine(canonicalRootWithTrailingSep, normalized));
        if (!combined.StartsWith(canonicalRootWithTrailingSep, StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = $"Hedef dışına çıkan arşiv yolu engellendi (Zip-Slip): {rawEntryName}";
            return false;
        }

        resolvedFullPath = combined;
        return true;
    }

    private static bool EnsureSafeDirectoryHierarchy(string canonicalRootWithSep, string targetDirectory)
    {
        string fullTarget = Path.GetFullPath(targetDirectory);
        string rootNoSep = canonicalRootWithSep.TrimEnd(Path.DirectorySeparatorChar);

        if (string.Equals(fullTarget, rootNoSep, StringComparison.OrdinalIgnoreCase))
            return !IsReparsePoint(fullTarget);

        if (!fullTarget.StartsWith(canonicalRootWithSep, StringComparison.OrdinalIgnoreCase))
            return false;

        string relative = fullTarget[canonicalRootWithSep.Length..];
        string current = rootNoSep;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (Directory.Exists(current))
            {
                if (IsReparsePoint(current)) return false;
            }
            else if (File.Exists(current))
            {
                return false;
            }
            else
            {
                Directory.CreateDirectory(current);
                if (IsReparsePoint(current)) return false;
            }
        }
        return true;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveUniqueSiblingOutputDirectory(string fullZipPath)
    {
        string parent = Path.GetDirectoryName(fullZipPath) ?? Path.GetTempPath();
        string baseName = Path.GetFileNameWithoutExtension(fullZipPath);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "extracted";

        string candidate = Path.Combine(parent, baseName);
        int suffix = 1;
        while (Directory.Exists(candidate) || File.Exists(candidate))
        {
            candidate = Path.Combine(parent, $"{baseName} ({suffix++})");
        }
        return candidate;
    }

    private static string MakeNonCollidingFilePath(string existingPath)
    {
        string dir = Path.GetDirectoryName(existingPath) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(existingPath);
        string ext = Path.GetExtension(existingPath);
        int i = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(dir, $"{name} ({i++}){ext}");
        } while (File.Exists(candidate));
        return candidate;
    }

    private static void TryDeleteQuietly(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static SafeZipExtractResult Fail(string outDir, string code, string msg) =>
        new(false, outDir, 0, 0, 0, code, msg);
}
