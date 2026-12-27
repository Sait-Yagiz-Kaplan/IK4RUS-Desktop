using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Core.Clipboard;

public enum ClipboardItemKind
{
    Text,
    Image,
    Files
}

public enum ClipboardTextSubtype
{
    Plain,
    Code,
    Url
}

public enum ClipboardSkipReason
{
    None,
    Disabled,
    Paused,
    ExcludedApp,
    SensitiveFormat,
    SecretScreened,
    EmptyOrTooLarge,
    SuppressedSelfCopy
}

/// <summary>
/// Local deterministic classifier & secret screener for Clipboard Studio 2.0.
/// Never logs, persists, or transmits screened secrets.
/// </summary>
public static partial class ClipboardContentAnalyzer
{
    private static readonly Regex PemPrivateKeyRx = new(
        @"-----BEGIN\s+[A-Z0-9 ]*PRIVATE KEY-----",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex KnownTokenRx = new(
        @"(?:\b(?:gh[pousr]_[A-Za-z0-9_]{20,}|github_pat_[A-Za-z0-9_]{20,}|AKIA[0-9A-Z]{16}|ASIA[0-9A-Z]{16}|sk-(?:proj-|live-|test-)?[A-Za-z0-9_-]{20,}|AIza[0-9A-Za-z\-_]{35}|xox[baprs]-[0-9A-Za-z-]{10,}|glpat-[A-Za-z0-9\-_]{20,})\b|eyJ[A-Za-z0-9_-]{12,}\.eyJ[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{12,})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CredentialAssignRx = new(
        @"(?im)(?:^|[;\s&])(?:password|passwd|pwd|secret|client_secret|api[_-]?key|access[_-]?token|refresh[_-]?token|private[_-]?key|auth[_-]?token)\s*[:=]\s*[^\s;""']{6,}|\bBearer\s+[A-Za-z0-9\-._~+/]{20,}=*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool LooksLikeSecret(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string trimmed = text.Trim();

        if (PemPrivateKeyRx.IsMatch(trimmed)) return true;
        if (KnownTokenRx.IsMatch(trimmed)) return true;
        if (CredentialAssignRx.IsMatch(trimmed)) return true;

        // High-entropy single-token password heuristic: 12..64 non-whitespace chars with all 4 character classes
        // Exclude ordinary URLs and Windows/POSIX file paths
        if (trimmed.Length is >= 12 and <= 64 &&
            !trimmed.Any(char.IsWhiteSpace) &&
            !trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains(":\\", StringComparison.Ordinal) &&
            !trimmed.StartsWith("/", StringComparison.Ordinal))
        {
            bool hasUpper = false, hasLower = false, hasDigit = false, hasSymbol = false;
            foreach (char c in trimmed)
            {
                if (char.IsUpper(c)) hasUpper = true;
                else if (char.IsLower(c)) hasLower = true;
                else if (char.IsDigit(c)) hasDigit = true;
                else hasSymbol = true;
            }
            if (hasUpper && hasLower && hasDigit && hasSymbol)
            {
                int distinct = trimmed.Distinct().Count();
                if (distinct >= Math.Min(10, trimmed.Length - 2))
                    return true;
            }
        }

        return false;
    }

    public static (ClipboardTextSubtype Subtype, string Hint) ClassifyText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (ClipboardTextSubtype.Plain, string.Empty);
        string trimmed = text.Trim();

        // 1. Single-line HTTP/HTTPS URL
        if (!trimmed.Contains('\n') && !trimmed.Contains('\r') && !trimmed.Any(char.IsWhiteSpace) &&
            Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return (ClipboardTextSubtype.Url, uri.Host);
        }

        // 2. Structured code / markup / JSON / SQL / scripts
        if ((trimmed.StartsWith('{') && trimmed.EndsWith('}')) ||
            (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Contains(':')))
        {
            if (trimmed.Contains("\":") || trimmed.Contains("\": "))
                return (ClipboardTextSubtype.Code, "JSON");
        }

        if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("#!/", StringComparison.Ordinal))
            return (ClipboardTextSubtype.Code, "CODE");

        if (trimmed.StartsWith("<", StringComparison.Ordinal) && trimmed.EndsWith(">", StringComparison.Ordinal) &&
            (trimmed.Contains("</", StringComparison.Ordinal) || trimmed.Contains("/>", StringComparison.Ordinal)))
            return (ClipboardTextSubtype.Code, "XML/HTML");

        int codeSignals = 0;
        string lang = "CODE";

        if (trimmed.Contains("using System", StringComparison.Ordinal) ||
            trimmed.Contains("namespace ", StringComparison.Ordinal) ||
            trimmed.Contains("public class ", StringComparison.Ordinal) ||
            trimmed.Contains("private readonly ", StringComparison.Ordinal) ||
            trimmed.Contains("async Task", StringComparison.Ordinal))
        {
            codeSignals += 3;
            lang = "C#";
        }
        else if (trimmed.Contains("function ", StringComparison.Ordinal) ||
                 trimmed.Contains("const ", StringComparison.Ordinal) ||
                 trimmed.Contains("export default", StringComparison.Ordinal) ||
                 trimmed.Contains("=> {", StringComparison.Ordinal))
        {
            codeSignals += 2;
            lang = "JS/TS";
        }
        else if (trimmed.Contains("def ", StringComparison.Ordinal) && trimmed.Contains(":\n", StringComparison.Ordinal) ||
                 trimmed.Contains("import ", StringComparison.Ordinal) && trimmed.Contains("from ", StringComparison.Ordinal))
        {
            codeSignals += 2;
            lang = "PY";
        }
        else if (Regex.IsMatch(trimmed, @"\b(SELECT|INSERT\s+INTO|UPDATE\s+\w+\s+SET|DELETE\s+FROM|CREATE\s+TABLE)\b", RegexOptions.IgnoreCase))
        {
            codeSignals += 3;
            lang = "SQL";
        }
        else if (trimmed.Contains("Get-ChildItem", StringComparison.OrdinalIgnoreCase) ||
                 trimmed.Contains("ForEach-Object", StringComparison.OrdinalIgnoreCase) ||
                 trimmed.Contains("Where-Object", StringComparison.OrdinalIgnoreCase))
        {
            codeSignals += 3;
            lang = "PS1";
        }

        int lineCount = 1 + trimmed.Count(c => c == '\n');
        if (lineCount >= 2)
        {
            if (trimmed.Contains('{') && trimmed.Contains('}')) codeSignals++;
            if (trimmed.Contains(";\n", StringComparison.Ordinal) || trimmed.Contains(";\r\n", StringComparison.Ordinal) || trimmed.EndsWith(';')) codeSignals++;
            if (trimmed.Contains("    ", StringComparison.Ordinal) || trimmed.Contains('\t')) codeSignals++;
            if (trimmed.Contains("==", StringComparison.Ordinal) || trimmed.Contains("!=", StringComparison.Ordinal) || trimmed.Contains("=>", StringComparison.Ordinal)) codeSignals++;
        }

        if (codeSignals >= 2)
            return (ClipboardTextSubtype.Code, lang);

        return (ClipboardTextSubtype.Plain, string.Empty);
    }

    public static string BuildNumberedPreview(string text, int maxLines = 120, int maxChars = 12_000)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string bounded = text.Length > maxChars ? text[..maxChars] + "\n… (kısaltıldı)" : text;
        string[] lines = bounded.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int take = Math.Min(lines.Length, maxLines);
        var sb = new StringBuilder(Math.Min(bounded.Length + take * 6, 16_384));
        for (int i = 0; i < take; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append((i + 1).ToString().PadLeft(3));
            sb.Append(" │ ");
            sb.Append(lines[i]);
        }
        if (lines.Length > maxLines)
            sb.Append($"\n… (+{lines.Length - maxLines} satır)");
        return sb.ToString();
    }
}

public sealed class ClipboardEntry : INotifyPropertyChanged
{
    private bool _isPinned;
    private bool _isFavorite;
    private BitmapSource? _previewImage;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public ClipboardItemKind Kind { get; init; }
    public ClipboardTextSubtype TextSubtype { get; init; } = ClipboardTextSubtype.Plain;
    public string SubtypeHint { get; init; } = string.Empty;
    public string? TextContent { get; init; }
    public List<string> FilePaths { get; init; } = [];
    public byte[]? ImagePngBytes { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    public string SourceApp { get; init; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string ContentHash { get; init; } = string.Empty;

    public bool IsCode => Kind == ClipboardItemKind.Text && TextSubtype == ClipboardTextSubtype.Code;
    public bool IsUrl => Kind == ClipboardItemKind.Text && TextSubtype == ClipboardTextSubtype.Url;
    public int LineCount => string.IsNullOrEmpty(TextContent) ? 0 : 1 + TextContent.Count(c => c == '\n');

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned == value) return;
            _isPinned = value;
            OnPropertyChanged();
        }
    }

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            OnPropertyChanged();
        }
    }

    public bool HasPreviewImage => Kind == ClipboardItemKind.Image && PreviewImage is not null;

    public BitmapSource? PreviewImage
    {
        get
        {
            if (_previewImage is null && ImagePngBytes is { Length: > 0 })
            {
                _previewImage = TryDecodeThumbnail(ImagePngBytes, 96);
            }
            return _previewImage;
        }
        set
        {
            _previewImage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasPreviewImage));
        }
    }

    public BitmapSource? FullPreviewImage =>
        ImagePngBytes is { Length: > 0 } ? TryDecodeThumbnail(ImagePngBytes, 420) : null;

    public string DisplayTitle
    {
        get
        {
            return Kind switch
            {
                ClipboardItemKind.Image => ImageWidth > 0 && ImageHeight > 0
                    ? $"Görsel · {ImageWidth}×{ImageHeight}"
                    : "Görsel",
                ClipboardItemKind.Files => FilePaths.Count == 1
                    ? Path.GetFileName(FilePaths[0])
                    : $"{FilePaths.Count} dosya referansı",
                _ => BuildSingleLinePreview(TextContent ?? string.Empty, 86)
            };
        }
    }

    public string Subtitle
    {
        get
        {
            string meta = Kind switch
            {
                ClipboardItemKind.Image => $"{FormatBytes(ImagePngBytes?.Length ?? 0)}",
                ClipboardItemKind.Files => FilePaths.Count > 0 ? FilePaths[0] : string.Empty,
                _ when TextSubtype == ClipboardTextSubtype.Url && !string.IsNullOrEmpty(SubtypeHint) => SubtypeHint,
                _ when TextSubtype == ClipboardTextSubtype.Code => $"{(string.IsNullOrEmpty(SubtypeHint) ? "CODE" : SubtypeHint)} · {LineCount} satır",
                _ => $"{(TextContent?.Length ?? 0)} kar."
            };
            string time = CreatedUtc.ToLocalTime().ToString("HH:mm");
            return string.IsNullOrWhiteSpace(SourceApp)
                ? $"{meta} · {time}"
                : $"{SourceApp} · {meta} · {time}";
        }
    }

    public string KindLabel => Kind switch
    {
        ClipboardItemKind.Image => "IMG",
        ClipboardItemKind.Files => "FILE",
        _ => TextSubtype switch
        {
            ClipboardTextSubtype.Code => string.IsNullOrEmpty(SubtypeHint) || SubtypeHint.Length > 4 ? "CODE" : SubtypeHint,
            ClipboardTextSubtype.Url => "URL",
            _ => "TXT"
        }
    };

    public string PlainTextRepresentation => Kind switch
    {
        ClipboardItemKind.Text => TextContent ?? string.Empty,
        ClipboardItemKind.Files => string.Join(Environment.NewLine, FilePaths),
        ClipboardItemKind.Image => $"[Image {ImageWidth}x{ImageHeight}]",
        _ => string.Empty
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static string BuildSingleLinePreview(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string single = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return single.Length <= maxChars ? single : single[..maxChars] + "…";
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    internal static BitmapSource? TryDecodeThumbnail(byte[] pngBytes, int decodeWidth)
    {
        try
        {
            using var ms = new MemoryStream(pngBytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = decodeWidth;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Direct Windows DPAPI wrapper (crypt32.dll CryptProtectData / CryptUnprotectData, CurrentUser scope).
/// Protects optional persistent clipboard storage at rest with zero external packages and zero network access.
/// </summary>
public static class WindowsDpapiProtector
{
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("IK4RUS.Desktop.V03.Clipboard.DPAPI.v1");

    public static byte[] Protect(byte[] plainBytes)
    {
        if (plainBytes.Length == 0) return [];
        var inBlob = CreateBlob(plainBytes);
        var entropyBlob = CreateBlob(AppEntropy);
        var outBlob = default(DATA_BLOB);
        try
        {
            if (!CryptProtectData(ref inBlob, "IK4RUS Clipboard", ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                throw new CryptographicException($"CryptProtectData failed (Win32 {Marshal.GetLastWin32Error()})");

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeHGlobalBlob(inBlob);
            FreeHGlobalBlob(entropyBlob);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    public static byte[] Unprotect(byte[] protectedBytes)
    {
        if (protectedBytes.Length == 0) return [];
        var inBlob = CreateBlob(protectedBytes);
        var entropyBlob = CreateBlob(AppEntropy);
        var outBlob = default(DATA_BLOB);
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                throw new CryptographicException($"CryptUnprotectData failed (Win32 {Marshal.GetLastWin32Error()})");

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            FreeHGlobalBlob(inBlob);
            FreeHGlobalBlob(entropyBlob);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static DATA_BLOB CreateBlob(byte[] bytes)
    {
        IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DATA_BLOB { cbData = bytes.Length, pbData = ptr };
    }

    private static void FreeHGlobalBlob(DATA_BLOB blob)
    {
        if (blob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(blob.pbData);
    }
}

/// <summary>
/// Privacy-first local clipboard history manager for IK4RUS Desktop V0.3.
/// Guarantees:
/// 1) Strictly OFF by default until the user explicitly enables EnableClipboardHistory.
/// 2) Local-only; zero network I/O; clipboard contents are NEVER written to logs or console.
/// 3) Skips Windows sensitive clipboard markers (ExcludeClipboardContentFromMonitorProcessing,
///    CanIncludeInClipboardHistory=0, Clipboard Viewer Ignore) and excluded password-manager apps.
/// 4) Supports Incognito mode, optional DPAPI-encrypted local persistence, retention & max-item limits.
/// </summary>
public sealed class ClipboardService : IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int MaxImageBytes = 4 * 1024 * 1024; // 4 MiB cap per clipboard image
    public const long MaxTotalImageBytes = 32 * 1024 * 1024; // 32 MiB bounded total image history budget
    private const int MaxTextChars = 200_000;

    public static readonly IReadOnlyList<string> SensitiveFormatNames =
    [
        "ExcludeClipboardContentFromMonitorProcessing",
        "CanIncludeInClipboardHistory",
        "Clipboard Viewer Ignore",
        "org.nspasteboard.ConcealedType",
        "org.nspasteboard.AutoGeneratedType",
        "Password"
    ];

    private readonly string _storagePath;
    private readonly HashSet<string> _excludedApps = new(StringComparer.OrdinalIgnoreCase);
    private HwndSource? _hwndSource;
    private bool _listenerAttached;
    private bool _disposed;
    private DateTime _suppressSelfCaptureUntilUtc = DateTime.MinValue;
    private string? _lastSelfCopiedHash;

    public ObservableCollection<ClipboardEntry> Items { get; } = [];

    public bool IsEnabled { get; private set; }
    public bool IsIncognitoMode { get; private set; }
    public bool IsPaused => IsIncognitoMode;
    public bool PersistEncrypted { get; private set; }
    public bool ScreenSecrets { get; private set; } = true;
    public int MaxItems { get; private set; } = 80;
    public int RetentionDays { get; private set; } = 7;
    public int RetentionHours { get; private set; } = 0; // 0 = use RetentionDays
    public ClipboardSkipReason LastSkippedReason { get; private set; } = ClipboardSkipReason.None;
    public int TotalScreenedCount { get; private set; }
    public long TotalImagePayloadBytes => Items.Sum(i => (long)(i.ImagePngBytes?.Length ?? 0));

    public IReadOnlyCollection<string> ExcludedApps => _excludedApps;

    public event Action? StateChanged;
    public event Action<ClipboardEntry>? EntryCaptured;

    public ClipboardService(string? customStoragePath = null)
    {
        _storagePath = customStoragePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IK4RUS", "Desktop", "clipboard_history.dpapi");
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardOwner();

    public void Configure(
        bool enabled,
        bool persistEncrypted,
        bool incognitoMode,
        int maxItems,
        int retentionDays,
        IEnumerable<string>? excludedApps,
        bool screenSecrets = true,
        int retentionHours = 0)
    {
        bool wasPersist = PersistEncrypted;
        IsEnabled = enabled;
        PersistEncrypted = persistEncrypted;
        IsIncognitoMode = incognitoMode;
        ScreenSecrets = screenSecrets;
        MaxItems = Math.Clamp(maxItems, 10, 500);
        RetentionDays = Math.Clamp(retentionDays, 1, 90);
        RetentionHours = Math.Clamp(retentionHours, 0, 168);

        _excludedApps.Clear();
        if (excludedApps is not null)
        {
            foreach (string app in excludedApps)
            {
                string norm = NormalizeProcessName(app);
                if (!string.IsNullOrEmpty(norm)) _excludedApps.Add(norm);
            }
        }

        if (IsEnabled && PersistEncrypted && Items.Count == 0)
        {
            TryLoadEncrypted();
        }
        else if (wasPersist && !PersistEncrypted)
        {
            DeleteEncryptedStore();
        }

        PruneExpired();
        EnforceMaxItems();
        SyncOsListener();
        StateChanged?.Invoke();
    }

    public void SetIncognitoMode(bool incognito)
    {
        if (IsIncognitoMode == incognito) return;
        IsIncognitoMode = incognito;
        SyncOsListener();
        StateChanged?.Invoke();
    }

    public void SetPaused(bool paused) => SetIncognitoMode(paused);

    /// <summary>
    /// Evaluates whether a clipboard event should be skipped based on privacy rules
    /// (disabled, paused/incognito, excluded app, or sensitive clipboard marker formats).
    /// </summary>
    public ClipboardSkipReason EvaluateSkipReason(string? sourceApp, IEnumerable<string>? presentFormats, bool canIncludeInHistoryFlag = true)
    {
        if (!IsEnabled) return ClipboardSkipReason.Disabled;
        if (IsIncognitoMode) return ClipboardSkipReason.Paused;
        if (!canIncludeInHistoryFlag) return ClipboardSkipReason.SensitiveFormat;

        if (!string.IsNullOrWhiteSpace(sourceApp))
        {
            string norm = NormalizeProcessName(sourceApp);
            if (_excludedApps.Contains(norm))
                return ClipboardSkipReason.ExcludedApp;
        }

        if (presentFormats is not null)
        {
            foreach (string fmt in presentFormats)
            {
                if (string.IsNullOrWhiteSpace(fmt)) continue;
                if (fmt.Equals("ExcludeClipboardContentFromMonitorProcessing", StringComparison.OrdinalIgnoreCase) ||
                    fmt.Equals("Clipboard Viewer Ignore", StringComparison.OrdinalIgnoreCase) ||
                    fmt.Equals("org.nspasteboard.ConcealedType", StringComparison.OrdinalIgnoreCase) ||
                    fmt.Equals("org.nspasteboard.AutoGeneratedType", StringComparison.OrdinalIgnoreCase) ||
                    fmt.Equals("Password", StringComparison.OrdinalIgnoreCase))
                {
                    return ClipboardSkipReason.SensitiveFormat;
                }
            }
        }

        return ClipboardSkipReason.None;
    }

    public bool ShouldSkipCapture(string? sourceApp, IEnumerable<string>? presentFormats, bool canIncludeInHistoryFlag = true) =>
        EvaluateSkipReason(sourceApp, presentFormats, canIncludeInHistoryFlag) != ClipboardSkipReason.None;

    /// <summary>
    /// Captures a text item (used by both live listener and synthetic test fixtures).
    /// Never logs text content; screens known secret/password patterns when ScreenSecrets is enabled.
    /// </summary>
    public ClipboardEntry? CaptureTextFixture(
        string? text,
        string sourceApp = "",
        IEnumerable<string>? presentFormats = null,
        bool canIncludeInHistoryFlag = true,
        DateTime? createdUtc = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            LastSkippedReason = ClipboardSkipReason.EmptyOrTooLarge;
            return null;
        }

        var skipReason = EvaluateSkipReason(sourceApp, presentFormats, canIncludeInHistoryFlag);
        if (skipReason != ClipboardSkipReason.None)
        {
            LastSkippedReason = skipReason;
            return null;
        }

        string bounded = text.Length > MaxTextChars ? text[..MaxTextChars] : text;
        if (ScreenSecrets && ClipboardContentAnalyzer.LooksLikeSecret(bounded))
        {
            LastSkippedReason = ClipboardSkipReason.SecretScreened;
            TotalScreenedCount++;
            return null;
        }

        string hash = ComputeHash("TXT:" + bounded);
        if (IsSuppressedSelfCopy(hash))
        {
            LastSkippedReason = ClipboardSkipReason.SuppressedSelfCopy;
            return null;
        }

        var (subtype, hint) = ClipboardContentAnalyzer.ClassifyText(bounded);
        LastSkippedReason = ClipboardSkipReason.None;

        var entry = new ClipboardEntry
        {
            Kind = ClipboardItemKind.Text,
            TextSubtype = subtype,
            SubtypeHint = hint,
            TextContent = bounded,
            SourceApp = NormalizeDisplayApp(sourceApp),
            CreatedUtc = createdUtc ?? DateTime.UtcNow,
            ContentHash = hash
        };

        return InsertOrBump(entry);
    }

    public ClipboardEntry? CaptureFilesFixture(
        IEnumerable<string>? filePaths,
        string sourceApp = "",
        IEnumerable<string>? presentFormats = null,
        bool canIncludeInHistoryFlag = true,
        DateTime? createdUtc = null)
    {
        if (filePaths is null) return null;
        if (ShouldSkipCapture(sourceApp, presentFormats, canIncludeInHistoryFlag)) return null;

        var list = filePaths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(64).ToList();
        if (list.Count == 0) return null;

        string hash = ComputeHash("FILES:" + string.Join('|', list));
        if (IsSuppressedSelfCopy(hash)) return null;

        var entry = new ClipboardEntry
        {
            Kind = ClipboardItemKind.Files,
            FilePaths = list,
            SourceApp = NormalizeDisplayApp(sourceApp),
            CreatedUtc = createdUtc ?? DateTime.UtcNow,
            ContentHash = hash
        };

        return InsertOrBump(entry);
    }

    public ClipboardEntry? CaptureImageFixture(
        byte[]? pngBytes,
        int width,
        int height,
        string sourceApp = "",
        IEnumerable<string>? presentFormats = null,
        bool canIncludeInHistoryFlag = true,
        DateTime? createdUtc = null)
    {
        if (pngBytes is null || pngBytes.Length == 0 || pngBytes.Length > MaxImageBytes) return null;
        if (ShouldSkipCapture(sourceApp, presentFormats, canIncludeInHistoryFlag)) return null;

        string hash = ComputeHash(pngBytes);
        if (IsSuppressedSelfCopy(hash)) return null;

        var entry = new ClipboardEntry
        {
            Kind = ClipboardItemKind.Image,
            ImagePngBytes = pngBytes,
            ImageWidth = width,
            ImageHeight = height,
            SourceApp = NormalizeDisplayApp(sourceApp),
            CreatedUtc = createdUtc ?? DateTime.UtcNow,
            ContentHash = hash
        };

        return InsertOrBump(entry);
    }

    public IReadOnlyList<ClipboardEntry> Query(string? search, string filter = "All")
    {
        string folded = LocalizationService.FoldTurkish((search ?? string.Empty).Trim());
        IEnumerable<ClipboardEntry> seq = Items;

        seq = filter switch
        {
            "Pinned" => seq.Where(i => i.IsPinned),
            "Favorites" => seq.Where(i => i.IsFavorite),
            "Text" => seq.Where(i => i.Kind == ClipboardItemKind.Text && i.TextSubtype == ClipboardTextSubtype.Plain),
            "AllText" => seq.Where(i => i.Kind == ClipboardItemKind.Text),
            "Code" => seq.Where(i => i.Kind == ClipboardItemKind.Text && i.TextSubtype == ClipboardTextSubtype.Code),
            "Url" or "Urls" => seq.Where(i => i.Kind == ClipboardItemKind.Text && i.TextSubtype == ClipboardTextSubtype.Url),
            "Images" => seq.Where(i => i.Kind == ClipboardItemKind.Image),
            "Files" => seq.Where(i => i.Kind == ClipboardItemKind.Files),
            _ => seq
        };

        if (!string.IsNullOrEmpty(folded))
        {
            seq = seq.Where(i =>
            {
                string hay = LocalizationService.FoldTurkish(
                    $"{i.TextContent} {string.Join(' ', i.FilePaths)} {i.SourceApp} {i.DisplayTitle} {i.SubtypeHint} {i.KindLabel}");
                return hay.Contains(folded, StringComparison.Ordinal);
            });
        }

        return seq.ToList();
    }

    public bool TogglePin(string id)
    {
        var item = Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return false;
        item.IsPinned = !item.IsPinned;
        ReorderPinnedFirst();
        PersistIfEnabled();
        StateChanged?.Invoke();
        return item.IsPinned;
    }

    public bool ToggleFavorite(string id)
    {
        var item = Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return false;
        item.IsFavorite = !item.IsFavorite;
        PersistIfEnabled();
        StateChanged?.Invoke();
        return item.IsFavorite;
    }

    public bool RemoveItem(string id)
    {
        var item = Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return false;
        Items.Remove(item);
        PersistIfEnabled();
        StateChanged?.Invoke();
        return true;
    }

    public int Clear(bool includePinned = false)
    {
        int removed = 0;
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            if (includePinned || !Items[i].IsPinned)
            {
                Items.RemoveAt(i);
                removed++;
            }
        }

        if (Items.Count == 0)
            DeleteEncryptedStore();
        else
            PersistIfEnabled();

        StateChanged?.Invoke();
        return removed;
    }

    public int PruneExpired(DateTime? nowUtc = null)
    {
        DateTime now = nowUtc ?? DateTime.UtcNow;
        DateTime cutoff = RetentionHours > 0
            ? now.AddHours(-RetentionHours)
            : now.AddDays(-RetentionDays);
        int removed = 0;
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            if (!Items[i].IsPinned && Items[i].CreatedUtc < cutoff)
            {
                Items.RemoveAt(i);
                removed++;
            }
        }
        if (removed > 0) PersistIfEnabled();
        return removed;
    }

    public bool CopyToSystemClipboard(ClipboardEntry entry, bool plainTextOnly = false)
    {
        try
        {
            _lastSelfCopiedHash = entry.ContentHash;
            _suppressSelfCaptureUntilUtc = DateTime.UtcNow.AddMilliseconds(900);

            if (plainTextOnly || entry.Kind == ClipboardItemKind.Text)
            {
                System.Windows.Clipboard.SetText(entry.PlainTextRepresentation, TextDataFormat.UnicodeText);
                return true;
            }

            if (entry.Kind == ClipboardItemKind.Files && entry.FilePaths.Count > 0)
            {
                var sc = new StringCollection();
                foreach (string p in entry.FilePaths) sc.Add(p);
                System.Windows.Clipboard.SetFileDropList(sc);
                return true;
            }

            if (entry.Kind == ClipboardItemKind.Image && entry.ImagePngBytes is { Length: > 0 })
            {
                var bmp = ClipboardEntry.TryDecodeThumbnail(entry.ImagePngBytes, 0);
                if (bmp is not null)
                {
                    System.Windows.Clipboard.SetImage(bmp);
                    return true;
                }
            }
        }
        catch
        {
            // Clipboard may be locked transiently by another app
        }
        return false;
    }

    public bool SaveEncrypted()
    {
        try
        {
            var dto = Items.Select(i => new PersistedClipboardRecord
            {
                Id = i.Id,
                Kind = i.Kind.ToString(),
                TextSubtype = i.TextSubtype.ToString(),
                SubtypeHint = i.SubtypeHint,
                TextContent = i.TextContent,
                FilePaths = i.FilePaths,
                ImageBase64 = i.ImagePngBytes is { Length: > 0 } ? Convert.ToBase64String(i.ImagePngBytes) : null,
                ImageWidth = i.ImageWidth,
                ImageHeight = i.ImageHeight,
                SourceApp = i.SourceApp,
                CreatedUtc = i.CreatedUtc,
                IsPinned = i.IsPinned,
                IsFavorite = i.IsFavorite,
                ContentHash = i.ContentHash
            }).ToList();

            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(dto);
            byte[] cipher = WindowsDpapiProtector.Protect(plain);

            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(_storagePath, cipher);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryLoadEncrypted()
    {
        if (!File.Exists(_storagePath)) return false;
        try
        {
            byte[] cipher = File.ReadAllBytes(_storagePath);
            if (cipher.Length == 0) return false;

            byte[] plain = WindowsDpapiProtector.Unprotect(cipher);
            var records = JsonSerializer.Deserialize<List<PersistedClipboardRecord>>(plain);
            if (records is null) return false;

            Items.Clear();
            foreach (var r in records)
            {
                if (!Enum.TryParse<ClipboardItemKind>(r.Kind, true, out var kind)) continue;
                ClipboardTextSubtype subtype = ClipboardTextSubtype.Plain;
                string hint = r.SubtypeHint ?? string.Empty;
                if (kind == ClipboardItemKind.Text)
                {
                    if (!string.IsNullOrWhiteSpace(r.TextSubtype) && Enum.TryParse<ClipboardTextSubtype>(r.TextSubtype, true, out var parsedSub))
                    {
                        subtype = parsedSub;
                    }
                    else
                    {
                        (subtype, hint) = ClipboardContentAnalyzer.ClassifyText(r.TextContent);
                    }
                }

                var entry = new ClipboardEntry
                {
                    Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N") : r.Id,
                    Kind = kind,
                    TextSubtype = subtype,
                    SubtypeHint = hint,
                    TextContent = r.TextContent,
                    FilePaths = r.FilePaths ?? [],
                    ImagePngBytes = !string.IsNullOrEmpty(r.ImageBase64) ? Convert.FromBase64String(r.ImageBase64) : null,
                    ImageWidth = r.ImageWidth,
                    ImageHeight = r.ImageHeight,
                    SourceApp = r.SourceApp ?? string.Empty,
                    CreatedUtc = r.CreatedUtc,
                    IsPinned = r.IsPinned,
                    IsFavorite = r.IsFavorite,
                    ContentHash = r.ContentHash ?? string.Empty
                };
                Items.Add(entry);
            }
            PruneExpired();
            EnforceMaxItems();
            ReorderPinnedFirst();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void DeleteEncryptedStore()
    {
        try
        {
            if (File.Exists(_storagePath)) File.Delete(_storagePath);
        }
        catch { }
    }

    private ClipboardEntry InsertOrBump(ClipboardEntry entry)
    {
        var existing = Items.FirstOrDefault(i => i.ContentHash == entry.ContentHash && i.Kind == entry.Kind);
        if (existing is not null)
        {
            existing.CreatedUtc = entry.CreatedUtc;
            Items.Remove(existing);
            InsertOrdered(existing);
            PersistIfEnabled();
            StateChanged?.Invoke();
            return existing;
        }

        InsertOrdered(entry);
        EnforceMaxItems();
        PersistIfEnabled();
        EntryCaptured?.Invoke(entry);
        StateChanged?.Invoke();
        return entry;
    }

    private void InsertOrdered(ClipboardEntry entry)
    {
        if (entry.IsPinned)
        {
            Items.Insert(0, entry);
            return;
        }

        int idx = 0;
        while (idx < Items.Count && Items[idx].IsPinned) idx++;
        Items.Insert(idx, entry);
    }

    private void ReorderPinnedFirst()
    {
        var ordered = Items
            .OrderByDescending(i => i.IsPinned)
            .ThenByDescending(i => i.CreatedUtc)
            .ToList();

        Items.Clear();
        foreach (var item in ordered) Items.Add(item);
    }

    private void EnforceMaxItems()
    {
        while (Items.Count > MaxItems)
        {
            int removeIdx = -1;
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (!Items[i].IsPinned)
                {
                    removeIdx = i;
                    break;
                }
            }
            if (removeIdx < 0) break; // All remaining are pinned
            Items.RemoveAt(removeIdx);
        }

        // Enforce strict total image payload budget by evicting oldest unpinned image entries first
        long totalImgBytes = TotalImagePayloadBytes;
        while (totalImgBytes > MaxTotalImageBytes)
        {
            int victimIdx = -1;
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (!Items[i].IsPinned && Items[i].Kind == ClipboardItemKind.Image && Items[i].ImagePngBytes is { Length: > 0 })
                {
                    victimIdx = i;
                    break;
                }
            }
            if (victimIdx < 0) break;
            totalImgBytes -= Items[victimIdx].ImagePngBytes!.Length;
            Items.RemoveAt(victimIdx);
        }
    }

    private void PersistIfEnabled()
    {
        if (IsEnabled && PersistEncrypted) SaveEncrypted();
    }

    private bool IsSuppressedSelfCopy(string hash) =>
        DateTime.UtcNow <= _suppressSelfCaptureUntilUtc &&
        string.Equals(hash, _lastSelfCopiedHash, StringComparison.Ordinal);

    private void SyncOsListener()
    {
        if (_disposed) return;

        bool shouldListen = IsEnabled && !IsIncognitoMode;
        if (shouldListen && !_listenerAttached)
        {
            try
            {
                if (_hwndSource is null)
                {
                    var p = new HwndSourceParameters("IK4RUS_ClipboardMonitor") { Width = 0, Height = 0, WindowStyle = 0 };
                    _hwndSource = new HwndSource(p);
                    _hwndSource.AddHook(WndProc);
                }
                _listenerAttached = AddClipboardFormatListener(_hwndSource.Handle);
            }
            catch
            {
                _listenerAttached = false;
            }
        }
        else if (!shouldListen && _listenerAttached && _hwndSource is not null)
        {
            try { RemoveClipboardFormatListener(_hwndSource.Handle); } catch { }
            _listenerAttached = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && IsEnabled && !IsIncognitoMode)
        {
            TryCaptureLiveClipboard();
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Reads live OS clipboard ONLY when explicitly triggered by WM_CLIPBOARDUPDATE while user has enabled history.
    /// Respects all Windows sensitivity flags and excluded password-manager processes.
    /// </summary>
    private void TryCaptureLiveClipboard()
    {
        if (!IsEnabled || IsIncognitoMode) return;
        try
        {
            string sourceApp = ResolveClipboardOwnerProcessName();
            IDataObject? dataObj = System.Windows.Clipboard.GetDataObject();
            if (dataObj is null) return;

            string[] formats = dataObj.GetFormats(autoConvert: false);
            bool canInclude = true;
            if (dataObj.GetDataPresent("CanIncludeInClipboardHistory", false))
            {
                object? flagData = dataObj.GetData("CanIncludeInClipboardHistory", false);
                if (flagData is MemoryStream ms && ms.Length >= 4)
                {
                    byte[] b = ms.ToArray();
                    if (BitConverter.ToInt32(b, 0) == 0) canInclude = false;
                }
            }

            if (ShouldSkipCapture(sourceApp, formats, canInclude)) return;

            if (System.Windows.Clipboard.ContainsFileDropList())
            {
                var files = System.Windows.Clipboard.GetFileDropList();
                var list = new List<string>(files.Count);
                foreach (string? f in files)
                {
                    if (!string.IsNullOrWhiteSpace(f)) list.Add(f);
                }
                CaptureFilesFixture(list, sourceApp, formats, canInclude);
            }
            else if (System.Windows.Clipboard.ContainsImage())
            {
                var bmp = System.Windows.Clipboard.GetImage();
                if (bmp is not null)
                {
                    using var ms = new MemoryStream();
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    enc.Save(ms);
                    CaptureImageFixture(ms.ToArray(), bmp.PixelWidth, bmp.PixelHeight, sourceApp, formats, canInclude);
                }
            }
            else if (System.Windows.Clipboard.ContainsText(TextDataFormat.UnicodeText))
            {
                string text = System.Windows.Clipboard.GetText(TextDataFormat.UnicodeText);
                CaptureTextFixture(text, sourceApp, formats, canInclude);
            }
        }
        catch
        {
            // Transient clipboard lock by another process
        }
    }

    private static string ResolveClipboardOwnerProcessName()
    {
        try
        {
            IntPtr owner = GetClipboardOwner();
            if (owner == IntPtr.Zero) owner = NativeMethods.GetForegroundWindow();
            if (owner == IntPtr.Zero) return string.Empty;

            NativeMethods.GetWindowThreadProcessId(owner, out uint pid);
            if (pid == 0) return string.Empty;
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string NormalizeProcessName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return trimmed.ToLowerInvariant();
    }

    private static string NormalizeDisplayApp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return trimmed;
    }

    private static string ComputeHash(string input)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes);
    }

    private static string ComputeHash(byte[] input)
    {
        byte[] bytes = SHA256.HashData(input);
        return Convert.ToHexString(bytes);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_listenerAttached && _hwndSource is not null)
        {
            try { RemoveClipboardFormatListener(_hwndSource.Handle); } catch { }
            _listenerAttached = false;
        }
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }

    private sealed class PersistedClipboardRecord
    {
        public string Id { get; set; } = string.Empty;
        public string Kind { get; set; } = "Text";
        public string? TextSubtype { get; set; }
        public string? SubtypeHint { get; set; }
        public string? TextContent { get; set; }
        public List<string>? FilePaths { get; set; }
        public string? ImageBase64 { get; set; }
        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }
        public string? SourceApp { get; set; }
        public DateTime CreatedUtc { get; set; }
        public bool IsPinned { get; set; }
        public bool IsFavorite { get; set; }
        public string? ContentHash { get; set; }
    }
}
