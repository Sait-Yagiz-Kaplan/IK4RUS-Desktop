using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IK4RUS.Desktop.Core.Media;

/// <summary>
/// Matches WinRT GlobalSystemMediaTransportControlsSessionPlaybackStatus (0..5).
/// </summary>
public enum MediaPlaybackState
{
    Closed = 0,
    Opened = 1,
    Changing = 2,
    Stopped = 3,
    Playing = 4,
    Paused = 5
}

public sealed record MediaSourceInfo(
    string SessionKey,
    string RawAppId,
    string DisplayName,
    int BasePriority,
    MediaPlaybackState PlaybackState,
    string Title,
    string Artist,
    bool IsSelected)
{
    public bool IsPlaying => PlaybackState == MediaPlaybackState.Playing;
    public int EffectivePriority => BasePriority + (IsPlaying ? 50 : PlaybackState == MediaPlaybackState.Paused ? 10 : 0);
}

public sealed record MediaPlaybackSnapshot(
    bool HasActiveSession,
    bool IsMock,
    string SessionKey,
    string RawSourceAppId,
    string SourceDisplayName,
    string Title,
    string Artist,
    string AlbumTitle,
    MediaPlaybackState PlaybackState,
    TimeSpan Position,
    TimeSpan Duration,
    DateTime LastTimelineUpdateUtc,
    bool CanPlay,
    bool CanPause,
    bool CanTogglePlayPause,
    bool CanNext,
    bool CanPrevious,
    bool CanSeek,
    BitmapSource? AlbumArt,
    string AlbumArtHash,
    Color? DominantAccentColor,
    IReadOnlyList<MediaSourceInfo> AvailableSources,
    bool IsSourcePinned = false)
{
    public static MediaPlaybackSnapshot Empty { get; } = new(
        HasActiveSession: false,
        IsMock: false,
        SessionKey: string.Empty,
        RawSourceAppId: string.Empty,
        SourceDisplayName: string.Empty,
        Title: string.Empty,
        Artist: string.Empty,
        AlbumTitle: string.Empty,
        PlaybackState: MediaPlaybackState.Closed,
        Position: TimeSpan.Zero,
        Duration: TimeSpan.Zero,
        LastTimelineUpdateUtc: DateTime.MinValue,
        CanPlay: false,
        CanPause: false,
        CanTogglePlayPause: false,
        CanNext: false,
        CanPrevious: false,
        CanSeek: false,
        AlbumArt: null,
        AlbumArtHash: string.Empty,
        DominantAccentColor: null,
        AvailableSources: []);

    public bool IsPlaying => HasActiveSession && PlaybackState == MediaPlaybackState.Playing;
    public bool IsPaused => HasActiveSession && PlaybackState == MediaPlaybackState.Paused;
    public bool HasDuration => Duration > TimeSpan.Zero;
    public bool SupportsAnyPlayPause => CanTogglePlayPause || CanPlay || CanPause;
    public string TrackKey => HasActiveSession ? $"{SessionKey}|{Title}|{Artist}" : string.Empty;

    public TimeSpan GetEstimatedPosition(DateTime utcNow)
    {
        if (!HasActiveSession) return TimeSpan.Zero;
        TimeSpan pos = Position;
        if (IsPlaying && LastTimelineUpdateUtc > DateTime.MinValue && LastTimelineUpdateUtc <= utcNow)
        {
            var elapsed = utcNow - LastTimelineUpdateUtc;
            if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromMinutes(15))
            {
                pos += elapsed;
            }
        }
        if (Duration > TimeSpan.Zero && pos > Duration) pos = Duration;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        return pos;
    }

    public double GetProgressRatio(DateTime utcNow)
    {
        if (!HasDuration) return 0.0;
        return Math.Clamp(GetEstimatedPosition(utcNow).TotalSeconds / Duration.TotalSeconds, 0.0, 1.0);
    }
}

public static class MediaSourceClassifier
{
    /// <summary>
    /// Classifies a real Windows GSMTC SourceAppUserModelId into a clean display label and priority.
    /// Priority: YouTube Music > YouTube > Spotify > Chrome > Edge > Firefox > Media Player > Other.
    /// </summary>
    public static (string DisplayName, int Priority) Classify(string? rawAppId, string? title = null, string? artist = null, string? album = null)
    {
        string app = (rawAppId ?? string.Empty).Trim();
        string lower = app.ToLowerInvariant();
        string combined = $"{lower} {(title ?? string.Empty).ToLowerInvariant()} {(album ?? string.Empty).ToLowerInvariant()}";

        // YouTube Music (Desktop PWA / Chrome/Edge App / YTM Desktop)
        if (lower.Contains("youtube music") ||
            lower.Contains("ytmusic") ||
            lower.Contains("th-ch.youtube-music") ||
            lower.Contains("cinhimbnkkaeohfgghhklpknlkffjgod") || // Official YouTube Music Chrome/Edge PWA ID
            (lower.Contains("music.youtube")))
        {
            return ("YouTube Music", 100);
        }

        // Browser playing YouTube Music vs YouTube
        bool isChrome = lower.Contains("chrome");
        bool isEdge = lower.Contains("msedge") || lower.Contains("edge");
        bool isZen = lower.Contains("zen.exe") || lower.Contains("zenbrowser") || lower.Contains("zen-browser") || lower.StartsWith("zen", StringComparison.Ordinal) || lower.Contains("\\zen\\");
        bool isFirefox = lower.Contains("firefox");
        bool isBrave = lower.Contains("brave");
        bool isOpera = lower.Contains("opera");

        if (isChrome || isEdge || isZen || isFirefox || isBrave || isOpera)
        {
            if (combined.Contains("youtube music"))
                return ("YouTube Music", 100);
            if (combined.Contains("youtube"))
                return ("YouTube", 90);
            if (isChrome) return ("Chrome", 70);
            if (isEdge) return ("Edge", 68);
            if (isZen) return ("Zen Browser", 67);
            if (isFirefox) return ("Firefox", 66);
            if (isBrave) return ("Brave", 65);
            return ("Opera", 64);
        }

        if (lower.Contains("youtube"))
            return ("YouTube", 90);

        if (lower.Contains("spotify"))
            return ("Spotify", 85);

        if (lower.Contains("zunemusic") || lower.Contains("mediaplayer") || lower.Contains("wmplayer"))
            return ("Media Player", 60);

        if (lower.Contains("vlc"))
            return ("VLC", 58);

        if (lower.Contains("foobar"))
            return ("foobar2000", 56);

        if (lower.Contains("applemusic") || lower.Contains("itunes"))
            return ("Apple Music", 80);

        if (lower.Contains("tidal"))
            return ("TIDAL", 78);

        if (lower.Contains("deezer"))
            return ("Deezer", 76);

        if (string.IsNullOrWhiteSpace(app))
            return ("Media", 40);

        // Clean executable or AUMID tail
        string cleaned = app;
        int bang = cleaned.IndexOf('!');
        if (bang > 0) cleaned = cleaned[..bang];
        int slash = Math.Max(cleaned.LastIndexOf('\\'), cleaned.LastIndexOf('/'));
        if (slash >= 0 && slash + 1 < cleaned.Length) cleaned = cleaned[(slash + 1)..];
        if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) cleaned = cleaned[..^4];
        if (cleaned.Contains('_'))
        {
            string head = cleaned.Split('_')[0];
            if (head.Contains('.')) head = head[(head.LastIndexOf('.') + 1)..];
            if (head.Length >= 2) cleaned = head;
        }

        if (cleaned.Length > 18) cleaned = cleaned[..18].TrimEnd();
        return (string.IsNullOrWhiteSpace(cleaned) ? "Media" : cleaned, 40);
    }
}

public static class AlbumArtProcessor
{
    public static string ComputeHash(byte[] bytes)
    {
        if (bytes.Length == 0) return string.Empty;
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash)[..16];
    }

    public static BitmapSource? DecodeFrozenBitmap(byte[] bytes, int decodeWidth = 192)
    {
        if (bytes.Length == 0) return null;
        try
        {
            using var ms = new System.IO.MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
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

    /// <summary>
    /// Extracts a restrained, dark-surface-compatible dominant accent tint from album artwork.
    /// Avoids neon oversaturation and ensures legible brightness on #080A09 obsidian glass.
    /// </summary>
    public static Color? ExtractSubtleDominantColor(BitmapSource? source)
    {
        if (source is null) return null;
        try
        {
            const int sampleSize = 24;
            var scaled = new TransformedBitmap(source, new ScaleTransform(
                sampleSize / Math.Max(1.0, source.PixelWidth),
                sampleSize / Math.Max(1.0, source.PixelHeight)));
            var formatted = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = formatted.PixelWidth;
            int h = formatted.PixelHeight;
            if (w <= 0 || h <= 0) return null;

            byte[] pixels = new byte[w * h * 4];
            formatted.CopyPixels(pixels, w * 4, 0);

            double sumR = 0, sumG = 0, sumB = 0, totalWeight = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i];
                byte g = pixels[i + 1];
                byte r = pixels[i + 2];
                byte a = pixels[i + 3];
                if (a < 128) continue;

                double rf = r / 255.0;
                double gf = g / 255.0;
                double bf = b / 255.0;
                double max = Math.Max(rf, Math.Max(gf, bf));
                double min = Math.Min(rf, Math.Min(gf, bf));
                double sat = max > 0.01 ? (max - min) / max : 0.0;
                double lum = 0.2126 * rf + 0.7152 * gf + 0.0722 * bf;

                // Favor mid-bright colorful pixels, reject near-black / pure white
                if (lum < 0.08 || lum > 0.94) continue;
                double weight = 0.2 + sat * sat * 2.5;
                sumR += rf * weight;
                sumG += gf * weight;
                sumB += bf * weight;
                totalWeight += weight;
            }

            if (totalWeight <= 0.01) return null;

            double avgR = sumR / totalWeight;
            double avgG = sumG / totalWeight;
            double avgB = sumB / totalWeight;

            // Clamp into a calm matte highlight band (readable WCAG contrast >= 6:1 on #080A09 obsidian, never neon)
            RgbToHsl(avgR, avgG, avgB, out double hue, out double s, out double l);
            s = Math.Clamp(s * 0.78, 0.18, 0.52);
            l = Math.Clamp(l, 0.60, 0.76);
            HslToRgb(hue, s, l, out double outR, out double outG, out double outB);

            return Color.FromRgb(
                (byte)Math.Round(outR * 255.0),
                (byte)Math.Round(outG * 255.0),
                (byte)Math.Round(outB * 255.0));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Creates an explicitly synthetic geometric album cover strictly for offline UI captures & tests.
    /// Contains zero real user media data.
    /// </summary>
    public static BitmapSource CreateSyntheticMockAlbumArt(Color primary, Color secondary, int size = 192)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var bg = new LinearGradientBrush(
                Color.FromRgb(16, 20, 18),
                Color.FromRgb(
                    (byte)Math.Clamp(primary.R * 0.35 + 10, 0, 255),
                    (byte)Math.Clamp(primary.G * 0.35 + 12, 0, 255),
                    (byte)Math.Clamp(primary.B * 0.35 + 10, 0, 255)),
                new Point(0, 0),
                new Point(1, 1));
            dc.DrawRectangle(bg, null, new Rect(0, 0, size, size));

            // Concentric matte vinyl / acoustic wave rings
            var ringPen1 = new Pen(new SolidColorBrush(Color.FromArgb(0x38, primary.R, primary.G, primary.B)), 1.5);
            var ringPen2 = new Pen(new SolidColorBrush(Color.FromArgb(0x22, secondary.R, secondary.G, secondary.B)), 1.0);
            var center = new Point(size * 0.5, size * 0.5);
            dc.DrawEllipse(null, ringPen2, center, size * 0.39, size * 0.39);
            dc.DrawEllipse(null, ringPen1, center, size * 0.28, size * 0.28);
            dc.DrawEllipse(
                new RadialGradientBrush(
                    Color.FromArgb(0x55, primary.R, primary.G, primary.B),
                    Color.FromArgb(0x00, primary.R, primary.G, primary.B)),
                null,
                center,
                size * 0.32,
                size * 0.32);

            // Subtle dot-matrix center motif
            var dotBrush = new SolidColorBrush(Color.FromArgb(0xCC, primary.R, primary.G, primary.B));
            double start = size * 0.39;
            double step = size * 0.055;
            for (int row = 0; row < 5; row++)
            {
                for (int col = 0; col < 5; col++)
                {
                    if ((row + col) % 2 == 0 || row == 2)
                    {
                        dc.DrawEllipse(dotBrush, null, new Point(start + col * step, start + row * step), 2.2, 2.2);
                    }
                }
            }
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
    {
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2.0;
        if (Math.Abs(max - min) < 1e-6)
        {
            h = 0;
            s = 0;
            return;
        }
        double d = max - min;
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        if (Math.Abs(max - r) < 1e-6) h = (g - b) / d + (g < b ? 6 : 0);
        else if (Math.Abs(max - g) < 1e-6) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h /= 6.0;
    }

    private static void HslToRgb(double h, double s, double l, out double r, out double g, out double b)
    {
        if (s <= 1e-6)
        {
            r = g = b = l;
            return;
        }
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        double p = 2 * l - q;
        r = HueToRgb(p, q, h + 1.0 / 3.0);
        g = HueToRgb(p, q, h);
        b = HueToRgb(p, q, h - 1.0 / 3.0);
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
        return p;
    }
}
