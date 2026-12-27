using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using IK4RUS.Desktop.Core.Media;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Shell.DynamicCore;

/// <summary>
/// Section 5.1 — All 5 Dynamic Core 2.0 display modes.
/// </summary>
public enum DynamicCoreDisplayMode
{
    Minimal,
    Classic,
    Extended,
    Floating,
    Auto
}

/// <summary>
/// Section 5.2 — Configurable behavior when the active media session is paused.
/// </summary>
public enum PausedMediaBehavior
{
    HideAfterDelay,
    StayCompact,
    HideImmediately
}

public sealed record DynamicCoreRestingGeometry(
    DynamicCoreDisplayMode EffectiveMode,
    double WidthDip,
    double HeightDip,
    bool ShowTrailingDots,
    bool ShowExtendedInfoStrip);

public sealed record FloatingSnapResult(
    double LeftDip,
    double TopDip,
    string SnappedEdge); // None | Top | Bottom | Left | Right | TopLeft | TopRight | BottomLeft | BottomRight

/// <summary>
/// Resolves Dynamic Core 2.0 resting geometry across all 5 display modes (Minimal, Classic, Extended,
/// Floating, Auto) and computes magnetic edge-snapping for Floating mode across any monitor topology.
/// </summary>
public static class DynamicCoreLayoutResolver
{
    public const double DefaultEdgeSnapThresholdDip = 16.0;
    public const double EdgeMarginDip = 12.0;

    public static DynamicCoreDisplayMode ParseMode(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && Enum.TryParse<DynamicCoreDisplayMode>(raw, ignoreCase: true, out var m)
            ? m
            : DynamicCoreDisplayMode.Classic;

    public static PausedMediaBehavior ParsePausedPolicy(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && Enum.TryParse<PausedMediaBehavior>(raw, ignoreCase: true, out var p)
            ? p
            : PausedMediaBehavior.HideAfterDelay;

    public static DynamicCoreRestingGeometry ResolveRestingGeometry(
        DynamicCoreDisplayMode requestedMode,
        bool hasActiveMedia,
        bool hasActiveFocus,
        bool hasLiveTelemetry,
        double sizeScale = 1.0,
        double? fixedWidthDip = null)
    {
        double scale = Math.Clamp(sizeScale, 0.8, 1.3);
        DynamicCoreDisplayMode effective = requestedMode;

        if (requestedMode == DynamicCoreDisplayMode.Auto)
        {
            if (hasActiveFocus || hasLiveTelemetry) effective = DynamicCoreDisplayMode.Extended;
            else if (hasActiveMedia) effective = DynamicCoreDisplayMode.Classic;
            else effective = DynamicCoreDisplayMode.Minimal;
        }

        double ApplyFixed(double adaptiveW) =>
            fixedWidthDip.HasValue && fixedWidthDip.Value >= 110.0
                ? Math.Round(Math.Clamp(fixedWidthDip.Value, 110.0, 520.0))
                : adaptiveW;

        return effective switch
        {
            DynamicCoreDisplayMode.Minimal => new DynamicCoreRestingGeometry(
                effective, ApplyFixed(Math.Round(136.0 * scale)), Math.Round(32.0 * scale),
                ShowTrailingDots: false, ShowExtendedInfoStrip: false),

            DynamicCoreDisplayMode.Extended => new DynamicCoreRestingGeometry(
                effective, ApplyFixed(Math.Round(364.0 * scale)), Math.Round(38.0 * scale),
                ShowTrailingDots: false, ShowExtendedInfoStrip: true),

            _ => new DynamicCoreRestingGeometry(
                effective, ApplyFixed(Math.Round(192.0 * scale)), Math.Round(36.0 * scale),
                ShowTrailingDots: true, ShowExtendedInfoStrip: false)
        };
    }

    /// <summary>
    /// Clamps and optionally magnetically snaps a Floating Dynamic Core capsule to the monitor's work-area edges.
    /// </summary>
    public static FloatingSnapResult ResolveFloatingPosition(
        MonitorInfoModel monitor,
        double proposedLeftDip,
        double proposedTopDip,
        double capsuleWidthDip,
        double capsuleHeightDip,
        bool enableEdgeSnap,
        double snapThresholdDip = DefaultEdgeSnapThresholdDip)
    {
        double minX = monitor.WorkDipLeft + EdgeMarginDip;
        double maxX = Math.Max(minX, monitor.WorkDipLeft + monitor.WorkDipWidth - capsuleWidthDip - EdgeMarginDip);
        double minY = monitor.WorkDipTop + EdgeMarginDip;
        double maxY = Math.Max(minY, monitor.WorkDipTop + monitor.WorkDipHeight - capsuleHeightDip - EdgeMarginDip);

        double x = Math.Clamp(proposedLeftDip, minX, maxX);
        double y = Math.Clamp(proposedTopDip, minY, maxY);

        if (!enableEdgeSnap)
            return new FloatingSnapResult(Math.Round(x), Math.Round(y), "None");

        string vEdge = string.Empty;
        string hEdge = string.Empty;

        if (Math.Abs(y - minY) <= snapThresholdDip) { y = minY; vEdge = "Top"; }
        else if (Math.Abs(y - maxY) <= snapThresholdDip) { y = maxY; vEdge = "Bottom"; }

        if (Math.Abs(x - minX) <= snapThresholdDip) { x = minX; hEdge = "Left"; }
        else if (Math.Abs(x - maxX) <= snapThresholdDip) { x = maxX; hEdge = "Right"; }

        string snapped = (vEdge, hEdge) switch
        {
            ("", "") => "None",
            (var v, "") => v,
            ("", var h) => h,
            (var v, var h) => v + h
        };

        return new FloatingSnapResult(Math.Round(x), Math.Round(y), snapped);
    }

    public static string FormatExtendedInfoStrip(
        IReadOnlyList<string> slots,
        double? cpuPercent,
        double? gpuPercent,
        TimeSpan? focusRemaining,
        string? focusTag,
        string? mediaTitle,
        DateTime? clockNow = null,
        bool showSeconds = false,
        bool showDate = false,
        TimeSpan? timerRemaining = null,
        string? upcomingCalendarTitle = null,
        bool isMicMuted = false,
        string? fileTransferLabel = null)
    {
        var parts = new List<string>();
        foreach (string slot in slots)
        {
            switch (slot.Trim().ToLowerInvariant())
            {
                case "clock":
                    if (clockNow.HasValue)
                    {
                        string fmt = showSeconds ? "HH:mm:ss" : "HH:mm";
                        string text = clockNow.Value.ToString(fmt, CultureInfo.CurrentCulture);
                        if (showDate)
                            text = $"{clockNow.Value.ToString("ddd d MMM", CultureInfo.CurrentCulture)} · {text}";
                        parts.Add(text);
                    }
                    break;
                case "focus":
                case "pomodoro":
                    if (focusRemaining.HasValue && focusRemaining.Value > TimeSpan.Zero)
                        parts.Add($"{(string.IsNullOrWhiteSpace(focusTag) ? "FOCUS" : focusTag)} {(int)focusRemaining.Value.TotalMinutes:D2}:{focusRemaining.Value.Seconds:D2}");
                    break;
                case "timer":
                    if (timerRemaining.HasValue && timerRemaining.Value > TimeSpan.Zero)
                        parts.Add($"TMR {(int)timerRemaining.Value.TotalMinutes:D2}:{timerRemaining.Value.Seconds:D2}");
                    break;
                case "calendar":
                    if (!string.IsNullOrWhiteSpace(upcomingCalendarTitle))
                        parts.Add(upcomingCalendarTitle.Length > 18 ? upcomingCalendarTitle[..18] + "…" : upcomingCalendarTitle);
                    break;
                case "mic":
                case "microphone":
                    if (isMicMuted)
                        parts.Add("MIC OFF");
                    break;
                case "transfer":
                case "filetransfer":
                    if (!string.IsNullOrWhiteSpace(fileTransferLabel))
                        parts.Add(fileTransferLabel.Length > 18 ? fileTransferLabel[..18] + "…" : fileTransferLabel);
                    break;
                case "telemetry":
                case "system":
                    if (cpuPercent.HasValue)
                    {
                        string gpu = gpuPercent.HasValue ? $" GPU {gpuPercent.Value:F0}%" : string.Empty;
                        parts.Add($"CPU {cpuPercent.Value:F0}%{gpu}");
                    }
                    break;
                case "media":
                    if (!string.IsNullOrWhiteSpace(mediaTitle))
                        parts.Add(mediaTitle.Length > 20 ? mediaTitle[..20] + "…" : mediaTitle);
                    break;
            }
        }
        return parts.Count > 0 ? string.Join(" · ", parts) : "IK4RUS";
    }
}

public sealed record MediaControlVisibilityState(
    bool ShowPlayPause,
    bool ShowPrevious,
    bool ShowNext,
    bool ShowSeekBar,
    bool AllowSeekInteraction,
    string? UnsupportedControlsHint);

/// <summary>
/// Section 5.2 — Source pinning priority resolver and honest media control visibility evaluator.
/// Never fabricates unsupported seek/next/prev controls.
/// </summary>
public static class DynamicCoreMediaPolicyEngine
{
    public static MediaSourceInfo? SelectPreferredSource(
        IReadOnlyList<MediaSourceInfo> sources,
        string? pinnedSessionKey,
        out bool usedPinnedSource)
    {
        usedPinnedSource = false;
        if (sources.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(pinnedSessionKey))
        {
            var pinned = sources.FirstOrDefault(s =>
                s.SessionKey.Equals(pinnedSessionKey, StringComparison.OrdinalIgnoreCase));
            if (pinned is not null)
            {
                usedPinnedSource = true;
                return pinned;
            }
        }

        // Priority: actively playing session first, then highest effective source priority
        return sources
            .OrderByDescending(s => s.IsPlaying)
            .ThenByDescending(s => s.EffectivePriority)
            .First();
    }

    public static MediaControlVisibilityState EvaluateControls(MediaPlaybackSnapshot snapshot)
    {
        if (!snapshot.HasActiveSession)
            return new MediaControlVisibilityState(false, false, false, false, false, "Aktif medya oturumu yok");

        var missing = new List<string>();
        if (!snapshot.CanSeek) missing.Add("Seek");
        if (!snapshot.CanNext) missing.Add("Next");
        if (!snapshot.CanPrevious) missing.Add("Prev");

        string? hint = missing.Count > 0
            ? $"Desteklenmeyen kontroller gizlendi: {string.Join(", ", missing)}"
            : null;

        return new MediaControlVisibilityState(
            ShowPlayPause: snapshot.SupportsAnyPlayPause,
            ShowPrevious: snapshot.CanPrevious,
            ShowNext: snapshot.CanNext,
            ShowSeekBar: snapshot.HasDuration,
            AllowSeekInteraction: snapshot.HasDuration && snapshot.CanSeek,
            UnsupportedControlsHint: hint);
    }
}

// ==================== SECTION 5.3 — AUTHORIZED LOCAL-ONLY LYRICS PROVIDER ====================

public sealed record SyncedLyricLine(TimeSpan Timestamp, string Text);

public sealed record LyricsResult(
    bool Available,
    string SourceLabel,
    IReadOnlyList<SyncedLyricLine> Lines,
    string? UnavailableReason)
{
    public static LyricsResult Unavailable(string reason) => new(false, "None", [], reason);

    public string? GetLineAt(TimeSpan position)
    {
        if (!Available || Lines.Count == 0) return null;
        string? current = null;
        for (int i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].Timestamp <= position) current = Lines[i].Text;
            else break;
        }
        return current;
    }
}

public interface ILyricsProvider
{
    LyricsResult TryLoadForLocalTrack(string? localAudioFilePath);
}

/// <summary>
/// Strictly authorized, read-only local `.lrc` sidecar lyrics reader (Section 5.2 / REQ-05-03).
/// Never fabricates lyrics and never scrapes unauthorized online services.
/// </summary>
public sealed partial class LocalLrcLyricsProvider : ILyricsProvider
{
    public const int MaxLrcBytes = 256 * 1024;

    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:[\.:](\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex LrcTimestampRegex();

    public LyricsResult TryLoadForLocalTrack(string? localAudioFilePath)
    {
        if (string.IsNullOrWhiteSpace(localAudioFilePath))
            return LyricsResult.Unavailable("Yerel medya dosyası yolu sağlanmadı (şarkı sözü uydurulmaz)");

        try
        {
            string lrcPath = Path.ChangeExtension(localAudioFilePath, ".lrc");
            if (!File.Exists(lrcPath))
                return LyricsResult.Unavailable("Yerel .lrc şarkı sözü dosyası bulunamadı");

            var fi = new FileInfo(lrcPath);
            if (fi.Length == 0 || fi.Length > MaxLrcBytes)
                return LyricsResult.Unavailable("Yerel .lrc dosyası geçersiz boyutta");

            string raw = File.ReadAllText(lrcPath);
            var lines = ParseLrc(raw);
            if (lines.Count == 0)
                return LyricsResult.Unavailable("Geçerli zaman damgalı şarkı sözü satırı yok");

            return new LyricsResult(true, Path.GetFileName(lrcPath), lines, null);
        }
        catch (Exception ex)
        {
            return LyricsResult.Unavailable($"Yerel .lrc okunamadı: {ex.Message}");
        }
    }

    public static IReadOnlyList<SyncedLyricLine> ParseLrc(string lrcContent)
    {
        var result = new List<SyncedLyricLine>();
        if (string.IsNullOrWhiteSpace(lrcContent)) return result;

        foreach (string rawLine in lrcContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var matches = LrcTimestampRegex().Matches(rawLine);
            if (matches.Count == 0) continue;

            string lyricText = LrcTimestampRegex().Replace(rawLine, string.Empty).Trim();
            if (string.IsNullOrEmpty(lyricText)) continue;

            foreach (Match m in matches)
            {
                int mins = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int secs = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int ms = 0;
                if (m.Groups[3].Success)
                {
                    string frac = m.Groups[3].Value;
                    ms = frac.Length == 2
                        ? int.Parse(frac, CultureInfo.InvariantCulture) * 10
                        : frac.Length == 1
                            ? int.Parse(frac, CultureInfo.InvariantCulture) * 100
                            : int.Parse(frac[..3], CultureInfo.InvariantCulture);
                }
                result.Add(new SyncedLyricLine(new TimeSpan(0, 0, mins, secs, ms), lyricText));
            }
        }

        result.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return result;
    }
}
