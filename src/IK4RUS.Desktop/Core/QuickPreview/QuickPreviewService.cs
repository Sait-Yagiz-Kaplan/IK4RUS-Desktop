using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.QuickPreview;

public enum PreviewContentKind
{
    Image,
    Text,
    Markdown,
    Json,
    SourceCode,
    Pdf,
    Audio,
    Video,
    Folder,
    Unsupported
}

public sealed class PreviewLoadResult
{
    public string FullPath { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public PreviewContentKind Kind { get; init; }
    public long SizeBytes { get; init; }
    public DateTime CreatedLocal { get; init; }
    public DateTime ModifiedLocal { get; init; }

    public BitmapSource? Image { get; init; }
    public int ImagePixelWidth { get; init; }
    public int ImagePixelHeight { get; init; }
    public int DecodedPixelWidth { get; init; }
    public int DecodedPixelHeight { get; init; }

    public string? TextBody { get; init; }
    public bool IsTextTruncated { get; init; }

    public string? PdfVersion { get; init; }
    public int PdfPageCount { get; init; }
    public string? PdfTitle { get; init; }
    public bool PdfIsPasswordProtected { get; init; }
    public PdfPreviewSession? PdfSession { get; init; }
    public BitmapSource? PdfFirstPageImage { get; init; }

    public int FolderFileCount { get; init; }
    public int FolderSubfolderCount { get; init; }
    public bool FolderScanTruncated { get; init; }
    public List<string> FolderEntries { get; init; } = [];

    public Uri? MediaUri { get; init; }
    public bool IsExecutableBlocked { get; init; }
    public string SafetyNote { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }

    public string SizeLabel => Kind == PreviewContentKind.Folder
        ? $"{FolderFileCount} dosya · {FolderSubfolderCount} klasör{(FolderScanTruncated ? "+" : "")}"
        : FormatBytes(SizeBytes);

    public string ResolutionLabel => ImagePixelWidth > 0 && ImagePixelHeight > 0
        ? $"{ImagePixelWidth} × {ImagePixelHeight} px"
        : string.Empty;

    public string KindTag => Kind switch
    {
        PreviewContentKind.Image => string.IsNullOrEmpty(Extension) ? "IMG" : Extension.TrimStart('.').ToUpperInvariant(),
        PreviewContentKind.Text => "TXT",
        PreviewContentKind.Markdown => "MD",
        PreviewContentKind.Json => "JSON",
        PreviewContentKind.SourceCode => string.IsNullOrEmpty(Extension) ? "CODE" : Extension.TrimStart('.').ToUpperInvariant(),
        PreviewContentKind.Pdf => "PDF",
        PreviewContentKind.Audio => string.IsNullOrEmpty(Extension) ? "AUDIO" : Extension.TrimStart('.').ToUpperInvariant(),
        PreviewContentKind.Video => "MP4",
        PreviewContentKind.Folder => "DIR",
        _ => string.IsNullOrEmpty(Extension) ? "FILE" : Extension.TrimStart('.').ToUpperInvariant()
    };

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "0 B";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }
}

/// <summary>
/// Strictly read-only async file preview loader for IK4RUS Quick Preview.
/// Security guarantee: NEVER executes any executable, macro, or external script.
/// </summary>
public static class QuickPreviewLoader
{
    public const int MaxTextPreviewBytes = 256 * 1024; // 256 KiB cap for non-blocking text preview
    public const int MaxFolderScanEntries = 5000;
    public const int MaxImageDecodeEdgePx = 2048;      // Caps 4K/8K decoded image memory <= 16 MiB
    public const long MaxImageDecodedBytesBudget = 16L * 1024 * 1024;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"
    };

    private static readonly HashSet<string> SourceCodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".xaml", ".xml", ".js", ".ts", ".tsx", ".jsx", ".py", ".cpp", ".c", ".h", ".hpp",
        ".rs", ".go", ".java", ".kt", ".ps1", ".sh", ".css", ".scss", ".html", ".htm",
        ".yml", ".yaml", ".toml", ".ini", ".cfg", ".sql", ".csproj", ".sln", ".props", ".targets", ".log"
    };

    private static readonly HashSet<string> BlockedExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".bat", ".cmd", ".com", ".scr", ".vbs", ".vbe", ".wsf", ".hta", ".cpl", ".dll", ".sys"
    };

    public static PreviewContentKind Classify(string path)
    {
        if (Directory.Exists(path)) return PreviewContentKind.Folder;
        string ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return PreviewContentKind.Unsupported;

        if (ImageExtensions.Contains(ext)) return PreviewContentKind.Image;
        if (ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)) return PreviewContentKind.Text;
        if (ext.Equals(".md", StringComparison.OrdinalIgnoreCase) || ext.Equals(".markdown", StringComparison.OrdinalIgnoreCase))
            return PreviewContentKind.Markdown;
        if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase)) return PreviewContentKind.Json;
        if (SourceCodeExtensions.Contains(ext)) return PreviewContentKind.SourceCode;
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return PreviewContentKind.Pdf;
        if (ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase) || ext.Equals(".wav", StringComparison.OrdinalIgnoreCase))
            return PreviewContentKind.Audio;
        if (ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase)) return PreviewContentKind.Video;
        return PreviewContentKind.Unsupported;
    }

    public static bool IsExecutableExtension(string path) =>
        BlockedExecutableExtensions.Contains(Path.GetExtension(path));

    public static IReadOnlyList<string> EnumerateSiblings(string fullPath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(fullPath.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return [fullPath];

            var entries = Directory.EnumerateFileSystemEntries(dir)
                .OrderBy(p => Directory.Exists(p) ? 0 : 1)
                .ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Take(500)
                .ToList();

            if (!entries.Any(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase)))
                entries.Insert(0, fullPath);
            return entries;
        }
        catch
        {
            return [fullPath];
        }
    }

    public static Task<PreviewLoadResult> LoadAsync(string path, CancellationToken ct = default)
    {
        return Task.Run(() => LoadInternal(path, ct), ct);
    }

    private static PreviewLoadResult LoadInternal(string rawPath, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string fullPath = Path.GetFullPath(rawPath);
        bool isDir = Directory.Exists(fullPath);
        bool isFile = !isDir && File.Exists(fullPath);

        if (!isDir && !isFile)
        {
            return new PreviewLoadResult
            {
                FullPath = fullPath,
                DisplayName = Path.GetFileName(fullPath),
                Kind = PreviewContentKind.Unsupported,
                ErrorMessage = "Dosya veya klasör bulunamadı."
            };
        }

        if (isDir) return LoadFolder(fullPath, ct);

        var fi = new FileInfo(fullPath);
        string ext = fi.Extension;
        var kind = Classify(fullPath);
        bool isExec = BlockedExecutableExtensions.Contains(ext);

        return kind switch
        {
            PreviewContentKind.Image => LoadImage(fi, ct),
            PreviewContentKind.Text or PreviewContentKind.Markdown or PreviewContentKind.SourceCode => LoadText(fi, kind, ct),
            PreviewContentKind.Json => LoadJson(fi, ct),
            PreviewContentKind.Pdf => LoadPdfAsync(fi, ct).GetAwaiter().GetResult(),
            PreviewContentKind.Audio or PreviewContentKind.Video => new PreviewLoadResult
            {
                FullPath = fi.FullName,
                DisplayName = fi.Name,
                Extension = ext,
                Kind = kind,
                SizeBytes = fi.Length,
                CreatedLocal = fi.CreationTime,
                ModifiedLocal = fi.LastWriteTime,
                MediaUri = new Uri(fi.FullName, UriKind.Absolute),
                SafetyNote = "Salt okunur yerel medya önizlemesi"
            },
            _ => new PreviewLoadResult
            {
                FullPath = fi.FullName,
                DisplayName = fi.Name,
                Extension = ext,
                Kind = PreviewContentKind.Unsupported,
                SizeBytes = fi.Length,
                CreatedLocal = fi.CreationTime,
                ModifiedLocal = fi.LastWriteTime,
                IsExecutableBlocked = isExec,
                SafetyNote = isExec
                    ? "Güvenlik: Yürütülebilir dosya/komut dosyası önizlemede kesinlikle çalıştırılmaz."
                    : "Bu dosya biçimi için salt okunur bilgi kartı gösteriliyor."
            }
        };
    }

    /// <summary>
    /// Memory-bounded, zero-file-lock, cancellable image loader (V0.3.5).
    /// Replaces unbounded File.ReadAllBytes: reads ONLY header dimensions first, computes a bounded
    /// DecodePixelWidth/DecodePixelHeight (<= 2048px, <= 16 MiB decoded budget even for 4K/8K images),
    /// decodes directly from stream with BitmapCacheOption.OnLoad, and releases the FileStream immediately.
    /// </summary>
    private static PreviewLoadResult LoadImage(FileInfo fi, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            if (fi.Length == 0)
                throw new InvalidDataException("Boş veya bozuk görsel dosyası.");

            int origW;
            int origH;
            using (var headerFs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                ct.ThrowIfCancellationRequested();
                var decoder = BitmapDecoder.Create(headerFs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var metaFrame = decoder.Frames.FirstOrDefault() ?? throw new InvalidDataException("Görsel karesi çözümlenemedi.");
                origW = metaFrame.PixelWidth;
                origH = metaFrame.PixelHeight;
                if (origW <= 0 || origH <= 0)
                    throw new InvalidDataException("Geçersiz görsel boyutları.");
            }

            ct.ThrowIfCancellationRequested();

            // Compute bounded decode dimensions within MaxImageDecodeEdgePx & 16 MiB BGRA32 memory budget
            int decodeW = origW;
            int decodeH = origH;
            double scale = 1.0;
            int maxSide = Math.Max(origW, origH);
            if (maxSide > MaxImageDecodeEdgePx)
            {
                scale = Math.Min(scale, (double)MaxImageDecodeEdgePx / maxSide);
            }
            long estBytes = (long)origW * origH * 4L;
            if (estBytes > MaxImageDecodedBytesBudget)
            {
                scale = Math.Min(scale, Math.Sqrt((double)MaxImageDecodedBytesBudget / estBytes));
            }
            if (scale < 1.0)
            {
                decodeW = Math.Max(1, (int)Math.Round(origW * scale));
                decodeH = Math.Max(1, (int)Math.Round(origH * scale));
            }

            BitmapImage bmp;
            using (var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                ct.ThrowIfCancellationRequested();
                bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (decodeW < origW || decodeH < origH)
                {
                    if (origW >= origH) bmp.DecodePixelWidth = decodeW;
                    else bmp.DecodePixelHeight = decodeH;
                }
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();
            }

            return new PreviewLoadResult
            {
                FullPath = fi.FullName,
                DisplayName = fi.Name,
                Extension = fi.Extension,
                Kind = PreviewContentKind.Image,
                SizeBytes = fi.Length,
                CreatedLocal = fi.CreationTime,
                ModifiedLocal = fi.LastWriteTime,
                Image = bmp,
                ImagePixelWidth = origW,
                ImagePixelHeight = origH,
                DecodedPixelWidth = bmp.PixelWidth,
                DecodedPixelHeight = bmp.PixelHeight,
                SafetyNote = decodeW < origW
                    ? $"Salt okunur görsel önizleme (bellek bütçesi için {bmp.PixelWidth}×{bmp.PixelHeight} ölçekli)"
                    : "Salt okunur görsel önizleme"
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new PreviewLoadResult
            {
                FullPath = fi.FullName,
                DisplayName = fi.Name,
                Extension = fi.Extension,
                Kind = PreviewContentKind.Unsupported,
                SizeBytes = fi.Length,
                CreatedLocal = fi.CreationTime,
                ModifiedLocal = fi.LastWriteTime,
                ErrorMessage = $"Görsel çözümlenemedi: {ex.Message}"
            };
        }
    }

    private static PreviewLoadResult LoadText(FileInfo fi, PreviewContentKind kind, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool truncated = fi.Length > MaxTextPreviewBytes;
        int toRead = (int)Math.Min(fi.Length, MaxTextPreviewBytes);
        byte[] buf = new byte[toRead];

        using (var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            int offset = 0;
            while (offset < toRead)
            {
                ct.ThrowIfCancellationRequested();
                int read = fs.Read(buf, offset, toRead - offset);
                if (read <= 0) break;
                offset += read;
            }
            if (offset < toRead) Array.Resize(ref buf, offset);
        }

        string text = DecodeUtf8Safe(buf);
        return new PreviewLoadResult
        {
            FullPath = fi.FullName,
            DisplayName = fi.Name,
            Extension = fi.Extension,
            Kind = kind,
            SizeBytes = fi.Length,
            CreatedLocal = fi.CreationTime,
            ModifiedLocal = fi.LastWriteTime,
            TextBody = text,
            IsTextTruncated = truncated,
            SafetyNote = "Salt okunur metin inceleme · hiçbir kod veya makro çalıştırılmaz"
        };
    }

    private static PreviewLoadResult LoadJson(FileInfo fi, CancellationToken ct)
    {
        var raw = LoadText(fi, PreviewContentKind.Json, ct);
        if (raw.IsTextTruncated || string.IsNullOrWhiteSpace(raw.TextBody))
            return raw;

        try
        {
            using var doc = JsonDocument.Parse(raw.TextBody);
            string pretty = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
            return new PreviewLoadResult
            {
                FullPath = raw.FullPath,
                DisplayName = raw.DisplayName,
                Extension = raw.Extension,
                Kind = PreviewContentKind.Json,
                SizeBytes = raw.SizeBytes,
                CreatedLocal = raw.CreatedLocal,
                ModifiedLocal = raw.ModifiedLocal,
                TextBody = pretty,
                IsTextTruncated = false,
                SafetyNote = "Doğrulanmış salt okunur JSON önizleme"
            };
        }
        catch
        {
            return raw;
        }
    }

    private static async Task<PreviewLoadResult> LoadPdfAsync(FileInfo fi, CancellationToken ct)
    {
        var meta = LoadPdfMetadata(fi, ct);
        var opened = await WindowsPdfInterop.OpenPdfAsync(fi.FullName, ct).ConfigureAwait(false);
        if (opened.Session is null)
        {
            return new PreviewLoadResult
            {
                FullPath = meta.FullPath,
                DisplayName = meta.DisplayName,
                Extension = meta.Extension,
                Kind = PreviewContentKind.Pdf,
                SizeBytes = meta.SizeBytes,
                CreatedLocal = meta.CreatedLocal,
                ModifiedLocal = meta.ModifiedLocal,
                PdfVersion = meta.PdfVersion,
                PdfPageCount = meta.PdfPageCount,
                PdfTitle = meta.PdfTitle,
                PdfIsPasswordProtected = opened.IsPasswordProtected,
                ErrorMessage = opened.ErrorMessage ?? "PDF çözümlenemedi.",
                SafetyNote = meta.SafetyNote
            };
        }

        BitmapSource? firstPage = null;
        try
        {
            firstPage = await opened.Session.RenderPageAsync(0, 1.0, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            opened.Session.Dispose();
            throw;
        }
        catch { }

        return new PreviewLoadResult
        {
            FullPath = meta.FullPath,
            DisplayName = meta.DisplayName,
            Extension = meta.Extension,
            Kind = PreviewContentKind.Pdf,
            SizeBytes = meta.SizeBytes,
            CreatedLocal = meta.CreatedLocal,
            ModifiedLocal = meta.ModifiedLocal,
            PdfVersion = meta.PdfVersion,
            PdfPageCount = opened.PageCount,
            PdfTitle = meta.PdfTitle,
            PdfIsPasswordProtected = opened.IsPasswordProtected,
            PdfSession = opened.Session,
            PdfFirstPageImage = firstPage,
            ImagePixelWidth = firstPage?.PixelWidth ?? 0,
            ImagePixelHeight = firstPage?.PixelHeight ?? 0,
            SafetyNote = "Yerel Windows.Data.Pdf salt okunur render · gömülü JavaScript/makro çalıştırılmaz"
        };
    }

    private static PreviewLoadResult LoadPdfMetadata(FileInfo fi, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string version = "1.x";
        int pageCount = 0;
        string title = string.Empty;

        try
        {
            int maxScan = (int)Math.Min(fi.Length, 2 * 1024 * 1024); // Bounded 2 MiB read-only scan
            byte[] data = new byte[maxScan];
            using (var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int read = fs.Read(data, 0, maxScan);
                if (read < maxScan) Array.Resize(ref data, read);
            }

            string ascii = Encoding.ASCII.GetString(data);
            var verMatch = Regex.Match(ascii, @"%PDF-(\d+\.\d+)");
            if (verMatch.Success) version = verMatch.Groups[1].Value;

            // Count /Type /Page objects (excluding /Pages)
            var pageMatches = Regex.Matches(ascii, @"/Type\s*/Page\b(?!s)");
            pageCount = pageMatches.Count;
            if (pageCount == 0)
            {
                var countMatch = Regex.Match(ascii, @"/Count\s+(\d+)");
                if (countMatch.Success && int.TryParse(countMatch.Groups[1].Value, out int c))
                    pageCount = c;
            }

            var titleMatch = Regex.Match(ascii, @"/Title\s*\(([^()]{1,120})\)");
            if (titleMatch.Success) title = titleMatch.Groups[1].Value.Trim();
        }
        catch { }

        return new PreviewLoadResult
        {
            FullPath = fi.FullName,
            DisplayName = fi.Name,
            Extension = fi.Extension,
            Kind = PreviewContentKind.Pdf,
            SizeBytes = fi.Length,
            CreatedLocal = fi.CreationTime,
            ModifiedLocal = fi.LastWriteTime,
            PdfVersion = version,
            PdfPageCount = pageCount,
            PdfTitle = title,
            SafetyNote = "Salt okunur PDF belge inceleme · gömülü JavaScript/makro çalıştırılmaz"
        };
    }

    private static PreviewLoadResult LoadFolder(string fullPath, CancellationToken ct)
    {
        var di = new DirectoryInfo(fullPath);
        int files = 0;
        int dirs = 0;
        long totalBytes = 0;
        bool truncated = false;
        var sample = new List<string>(32);

        try
        {
            int seen = 0;
            foreach (var entry in di.EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                seen++;
                if (seen > MaxFolderScanEntries)
                {
                    truncated = true;
                    break;
                }

                if (entry is DirectoryInfo)
                {
                    dirs++;
                    if (sample.Count < 28) sample.Add($"[DIR]  {entry.Name}");
                }
                else if (entry is FileInfo fi)
                {
                    files++;
                    totalBytes += fi.Length;
                    if (sample.Count < 28) sample.Add($"       {entry.Name}  ({PreviewLoadResult.FormatBytes(fi.Length)})");
                }
            }
        }
        catch { }

        return new PreviewLoadResult
        {
            FullPath = di.FullName,
            DisplayName = di.Name,
            Extension = string.Empty,
            Kind = PreviewContentKind.Folder,
            SizeBytes = totalBytes,
            CreatedLocal = di.CreationTime,
            ModifiedLocal = di.LastWriteTime,
            FolderFileCount = files,
            FolderSubfolderCount = dirs,
            FolderScanTruncated = truncated,
            FolderEntries = sample,
            SafetyNote = "Salt okunur klasör özeti"
        };
    }

    private static string DecodeUtf8Safe(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        return Encoding.UTF8.GetString(bytes);
    }
}

/// <summary>
/// Non-intrusive Windows Explorer Space trigger for IK4RUS Quick Preview.
/// Guarantees:
/// - Zero hook installed when Quick Preview is disabled.
/// - NEVER intercepts Space globally or during file renaming, search box input, or any text control.
/// - Strictly read-only Explorer selected-item inspection via Shell.Application COM.
/// </summary>
public sealed class ExplorerQuickPreviewMonitor : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int VK_SPACE = 0x20;
    private const uint GUI_CARETBLINKING = 0x00000001;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public NativeMethods.RECT rcCaret;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    private LowLevelKeyboardProc? _hookProc;
    private IntPtr _hookHandle;
    private bool _enabled;
    private bool _disposed;

    public bool IsHookActive => _hookHandle != IntPtr.Zero;

    public event Action<string>? ExplorerItemSpaceTriggered;

    public void SetEnabled(bool enabled)
    {
        if (_disposed) return;
        _enabled = enabled;
        if (enabled && _hookHandle == IntPtr.Zero)
        {
            _hookProc = HookCallback;
            IntPtr hMod = GetModuleHandle(Process.GetCurrentProcess().MainModule?.ModuleName);
            _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hMod, 0);
        }
        else if (!enabled && _hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
            _hookProc = null;
        }
    }

    /// <summary>
    /// Pure testable guard verifying Space is ONLY considered when Windows Explorer is foreground
    /// and user is NOT typing in a rename box, address bar, search field, or holding modifier keys.
    /// </summary>
    public static bool ShouldTriggerQuickPreview(
        string foregroundWindowClass,
        string focusedControlClass,
        bool caretBlinking,
        bool anyModifierPressed)
    {
        if (anyModifierPressed || caretBlinking)
            return false;

        bool isExplorer = foregroundWindowClass.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase) ||
                          foregroundWindowClass.Equals("ExploreWClass", StringComparison.OrdinalIgnoreCase);
        if (!isExplorer)
            return false;

        if (string.IsNullOrWhiteSpace(focusedControlClass))
            return true;

        string cls = focusedControlClass.Trim();
        if (cls.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            cls.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("Search", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("TextBox", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("ComboBox", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("InputSite", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _enabled && wParam == (IntPtr)WM_KEYDOWN)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (info.vkCode == VK_SPACE)
            {
                bool mods = (GetKeyState(0x11) & 0x8000) != 0 || // Ctrl
                            (GetKeyState(0x12) & 0x8000) != 0 || // Alt
                            (GetKeyState(0x10) & 0x8000) != 0 || // Shift
                            (GetKeyState(0x5B) & 0x8000) != 0;   // LWin

                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (!mods && fg != IntPtr.Zero)
                {
                    string fgClass = GetClassNameSafe(fg);
                    uint tid = NativeMethods.GetWindowThreadProcessId(fg, out _);
                    var gui = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
                    bool hasGui = tid != 0 && GetGUIThreadInfo(tid, ref gui);
                    string focusClass = hasGui && gui.hwndFocus != IntPtr.Zero ? GetClassNameSafe(gui.hwndFocus) : string.Empty;
                    bool caret = hasGui && ((gui.flags & GUI_CARETBLINKING) != 0 || gui.hwndCaret != IntPtr.Zero);

                    if (ShouldTriggerQuickPreview(fgClass, focusClass, caret, mods))
                    {
                        // Query selected path asynchronously off the hook thread so OS input latency stays < 1ms
                        IntPtr targetHwnd = fg;
                        Task.Run(() =>
                        {
                            string? selected = TryGetSelectedExplorerPath(targetHwnd);
                            if (!string.IsNullOrWhiteSpace(selected))
                            {
                                ExplorerItemSpaceTriggered?.Invoke(selected);
                            }
                        });
                    }
                }
            }
        }

        // Always pass Space through — NEVER swallow Space system-wide!
        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    /// <summary>
    /// Strictly read-only query of the active Explorer window's selected item via Shell.Application COM.
    /// </summary>
    public static string? TryGetSelectedExplorerPath(IntPtr explorerHwnd)
    {
        if (explorerHwnd == IntPtr.Zero) return null;
        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return null;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell is null) return null;

            dynamic windows = shell.Windows();
            int count = (int)windows.Count;
            for (int i = 0; i < count; i++)
            {
                dynamic? win = windows.Item(i);
                if (win is null) continue;
                long hwnd = (long)win.HWND;
                if ((IntPtr)hwnd != explorerHwnd) continue;

                dynamic? doc = win.Document;
                dynamic? selected = doc?.SelectedItems();
                if (selected is not null && (int)selected.Count > 0)
                {
                    dynamic? first = selected.Item(0);
                    string? path = first?.Path as string;
                    if (!string.IsNullOrWhiteSpace(path)) return path;
                }
            }
        }
        catch { }
        return null;
    }

    private static string GetClassNameSafe(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
        _hookProc = null;
    }
}
