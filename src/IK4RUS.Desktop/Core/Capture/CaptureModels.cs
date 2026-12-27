using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IK4RUS.Desktop.Core.Capture;

public enum CaptureMode
{
    Region,
    FullScreen,
    Window,
    Monitor,
    AllMonitors,
    RepeatLastRegion
}

public enum CaptureImageFormat
{
    Png,
    Jpeg,
    Webp
}

public enum CaptureAnnotationTool
{
    Select,
    Arrow,
    Line,
    Rectangle,
    Ellipse,
    Text,
    NumberedStep,
    Highlight,
    Blur,
    Pixelate,
    PermanentRedact,
    Crop
}

public enum BeautifierBackgroundKind
{
    None,
    Solid,
    Gradient,
    ThemePalette
}

public enum BeautifierFrameStyle
{
    None,
    Minimal,
    WindowBar,
    Glass
}

public sealed record CapturePixelRect(int X, int Y, int Width, int Height)
{
    public bool IsValid => Width > 0 && Height > 0;
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

public sealed record CaptureRequest(
    CaptureMode Mode,
    int DelaySeconds = 0,
    bool IncludeCursor = false,
    IntPtr TargetWindowHwnd = default,
    string? TargetMonitorDevice = null,
    CapturePixelRect? RegionRect = null);

public sealed record CaptureResult(
    bool Success,
    BitmapSource? Image,
    CapturePixelRect SourceRect,
    CaptureMode Mode,
    bool ProtectedContentBlocked,
    string Message);

public sealed record CaptureAnnotation(
    string Id,
    CaptureAnnotationTool Tool,
    double X1,
    double Y1,
    double X2,
    double Y2,
    string ColorHex = "#B5F5A2",
    double StrokeThickness = 3.0,
    double Opacity = 1.0,
    string Text = "",
    double FontSize = 18.0,
    string FontFamilyName = "Segoe UI",
    int StepNumber = 1,
    int EffectRadius = 10);

public sealed record CaptureBeautifierConfig(
    bool Enabled = false,
    BeautifierBackgroundKind BackgroundKind = BeautifierBackgroundKind.Gradient,
    string SolidHex = "#1A221D",
    string GradientStartHex = "#162A20",
    string GradientEndHex = "#0B1114",
    double GradientAngleDeg = 135.0,
    int PaddingPx = 40,
    int CornerRadiusPx = 14,
    double ShadowStrength = 0.45,
    BeautifierFrameStyle FrameStyle = BeautifierFrameStyle.WindowBar,
    string TemplateId = "pistachio-glow",
    string FrameTitle = "IK4RUS Capture")
{
    public static CaptureBeautifierConfig FromTemplate(string templateId) => templateId.ToLowerInvariant() switch
    {
        "pistachio-glow" => new(true, BeautifierBackgroundKind.Gradient, "#15211A", "#1C3B2B", "#0C1311", 135, 44, 14, 0.50, BeautifierFrameStyle.WindowBar, "pistachio-glow"),
        "obsidian-card" => new(true, BeautifierBackgroundKind.Solid, "#111316", "#111316", "#181C22", 135, 36, 12, 0.45, BeautifierFrameStyle.Minimal, "obsidian-card"),
        "porcelain-doc" => new(true, BeautifierBackgroundKind.Gradient, "#EEF1F5", "#F3F6FA", "#DCE4EE", 145, 42, 12, 0.28, BeautifierFrameStyle.WindowBar, "porcelain-doc"),
        "sunset-stage" => new(true, BeautifierBackgroundKind.Gradient, "#2A1822", "#5A2438", "#1A1930", 125, 48, 16, 0.55, BeautifierFrameStyle.Glass, "sunset-stage"),
        "nordic-slate" => new(true, BeautifierBackgroundKind.Gradient, "#1A2330", "#22344A", "#101822", 160, 40, 14, 0.42, BeautifierFrameStyle.Minimal, "nordic-slate"),
        "theme-palette" => new(true, BeautifierBackgroundKind.ThemePalette, "#141A16", "#1E3024", "#0C100E", 135, 44, 14, 0.48, BeautifierFrameStyle.Glass, "theme-palette"),
        _ => new(false, BeautifierBackgroundKind.None, "#141A16", "#141A16", "#141A16", 135, 0, 0, 0, BeautifierFrameStyle.None, "clean")
    };
}

public sealed record CaptureExportOptions(
    CaptureImageFormat Format = CaptureImageFormat.Png,
    int JpegQuality = 92,
    string FileNameTemplate = "IK4RUS_Capture_{timestamp}",
    string? OutputDirectory = null);

public sealed record CaptureExportResult(
    bool Success,
    string? FilePath,
    CaptureImageFormat Format,
    int PixelWidth,
    int PixelHeight,
    long ByteSize,
    string Message);

public sealed record ImageFormatSupportReport(
    bool PngSupported,
    bool JpegSupported,
    bool WebpSupported,
    string WebpDiagnostic)
{
    public IReadOnlyList<CaptureImageFormat> SupportedFormats
    {
        get
        {
            var list = new List<CaptureImageFormat>(3);
            if (PngSupported) list.Add(CaptureImageFormat.Png);
            if (JpegSupported) list.Add(CaptureImageFormat.Jpeg);
            if (WebpSupported) list.Add(CaptureImageFormat.Webp);
            return list;
        }
    }
}

public sealed record OcrExtractionResult(
    bool Supported,
    bool Success,
    string Text,
    string LanguageTag,
    string Diagnostic);

/// <summary>
/// Truthfully probes host OS WIC encoders so IK4RUS only exposes formats that can actually be encoded.
/// PNG and JPEG are always supported by WPF/WIC; WebP is only enabled if a real WIC WebP encoder is installed.
/// </summary>
public static class ImageFormatSupport
{
    private static readonly Guid ClsidWicImagingFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid IidWicImagingFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid GuidContainerFormatWebp = new("e094b0e2-67f2-45b3-b0ea-115337ca7cf3");
    private static ImageFormatSupportReport? _cached;

    public static ImageFormatSupportReport Probe()
    {
        if (_cached is not null) return _cached;

        bool webp = false;
        string webpDiag = "WIC WebP encoder not installed on host OS (PNG & JPEG active).";
        IntPtr factory = IntPtr.Zero;
        IntPtr encoder = IntPtr.Zero;
        try
        {
            Guid clsid = ClsidWicImagingFactory;
            Guid iid = IidWicImagingFactory;
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, ref iid, out factory);
            if (hr >= 0 && factory != IntPtr.Zero)
            {
                // IWICImagingFactory::CreateEncoder is vtable slot 8
                IntPtr vt = Marshal.ReadIntPtr(factory);
                var createEncoder = Marshal.GetDelegateForFunctionPointer<FnCreateEncoder>(Marshal.ReadIntPtr(vt, 8 * IntPtr.Size));
                Guid container = GuidContainerFormatWebp;
                int encHr = createEncoder(factory, ref container, IntPtr.Zero, out encoder);
                if (encHr >= 0 && encoder != IntPtr.Zero)
                {
                    webp = true;
                    webpDiag = "Native WIC WebP encoder verified.";
                }
                else
                {
                    webpDiag = $"WIC WebP encoder unavailable on host (HR=0x{encHr:X8}; PNG & JPEG active).";
                }
            }
        }
        catch (Exception ex)
        {
            webpDiag = $"WIC WebP probe unavailable ({ex.GetType().Name}); PNG & JPEG active.";
        }
        finally
        {
            if (encoder != IntPtr.Zero) Marshal.Release(encoder);
            if (factory != IntPtr.Zero) Marshal.Release(factory);
        }

        _cached = new ImageFormatSupportReport(true, true, webp, webpDiag);
        return _cached;
    }

    public static string BuildSafeOutputFilePath(CaptureExportOptions options, DateTime? timestamp = null)
    {
        string dir = !string.IsNullOrWhiteSpace(options.OutputDirectory)
            ? options.OutputDirectory
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "IK4RUS Captures");

        Directory.CreateDirectory(dir);
        DateTime ts = timestamp ?? DateTime.Now;
        string template = string.IsNullOrWhiteSpace(options.FileNameTemplate)
            ? "IK4RUS_Capture_{timestamp}"
            : options.FileNameTemplate;

        string name = template
            .Replace("{timestamp}", ts.ToString("yyyyMMdd_HHmmss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", ts.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", ts.ToString("HHmmss"), StringComparison.OrdinalIgnoreCase);

        foreach (char invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');
        name = name.Trim().Trim('.');
        if (string.IsNullOrWhiteSpace(name))
            name = $"IK4RUS_Capture_{ts:yyyyMMdd_HHmmss}";

        string ext = options.Format switch
        {
            CaptureImageFormat.Jpeg => ".jpg",
            CaptureImageFormat.Webp => ".webp",
            _ => ".png"
        };

        string candidate = Path.Combine(dir, name + ext);
        int suffix = 1;
        while (File.Exists(candidate) && suffix < 1000)
        {
            candidate = Path.Combine(dir, $"{name}_{suffix}{ext}");
            suffix++;
        }
        return candidate;
    }

    public static Color ParseHexOrDefault(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            object? obj = ColorConverter.ConvertFromString(hex.Trim());
            if (obj is Color c) return c;
        }
        catch { }
        return fallback;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnCreateEncoder(IntPtr self, ref Guid containerFormat, IntPtr guidVendor, out IntPtr ppIEncoder);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, ref Guid riid, out IntPtr ppv);
}
