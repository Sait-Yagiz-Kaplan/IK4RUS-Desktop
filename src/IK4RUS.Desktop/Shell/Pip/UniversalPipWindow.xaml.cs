using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Pip;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Pip;

/// <summary>
/// Safe DWM Live-Thumbnail Universal PiP Window.
/// Renders any supported non-protected HWND (full window or cropped region) via `DwmThumbnailSession`
/// without reparenting or mutating the source application. Supports aspect-locked resizing,
/// opacity control, topmost toggle, click-through (`WS_EX_TRANSPARENT`), multi-monitor magnetic snapping,
/// return-to-source focus, and deterministic cleanup on window or source closure.
/// </summary>
public partial class UniversalPipWindow : Window
{
    private readonly UniversalPipService _pipService;
    private readonly PipSessionModel _session;
    private readonly DwmThumbnailSession _thumbnail;
    private bool _isResizing;
    private Point _resizeStartScreen;
    private double _resizeStartWidth;
    private double _resizeStartHeight;
    private bool _isCaptureMode;
    private bool _suppressSlider;

    public string SessionId => _session.SessionId;
    public PipSessionModel Session => _session;
    public bool IsLiveDwmBound => _thumbnail.IsActive;
    public bool IsClickThroughApplied { get; private set; }

    public event Action<string>? StatusNotificationRequested;

    public UniversalPipWindow(
        UniversalPipService pipService,
        PipSessionModel session,
        IDwmThumbnailBackend? dwmBackend = null)
    {
        _pipService = pipService;
        _session = session;
        _thumbnail = new DwmThumbnailSession(dwmBackend);
        _suppressSlider = true;
        InitializeComponent();
        _suppressSlider = false;

        SourceInitialized += OnSourceInitialized;
        _pipService.SessionUpdated += OnSessionUpdated;
        _pipService.SessionClosed += OnSessionClosed;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        ApplySessionToUi();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: false);
        ApplyClickThroughWin32(_session.ClickThrough);
        if (!_isCaptureMode) BindAndRefreshThumbnail();
    }

    public void BindAndRefreshThumbnail()
    {
        if (_isCaptureMode || !IsVisible) return;
        IntPtr destHwnd = new WindowInteropHelper(this).Handle;
        if (destHwnd == IntPtr.Zero || _session.SourceHwnd == IntPtr.Zero || destHwnd == _session.SourceHwnd)
            return;

        var rect = ComputeViewportPixels();
        if (rect.IsEmpty) return;

        byte alpha = (byte)Math.Clamp((int)Math.Round(_session.Opacity * 255.0), 64, 255);
        if (_thumbnail.Bind(destHwnd, _session.SourceHwnd) &&
            _thumbnail.Update(rect, _session.SourceCrop, opacity: alpha, visible: true, preserveAspectRatio: _session.LockAspectRatio))
        {
            StatusPlaceholder.Visibility = Visibility.Collapsed;
            UpdateMetaStrip();
        }
        else
        {
            StatusPlaceholder.Visibility = Visibility.Visible;
            StatusSubText.Text = $"DWM HR=0x{_thumbnail.LastHResult:X8}";
        }
    }

    public void ApplyResize(double targetWidth, double targetHeight)
    {
        var (w, h) = UniversalPipService.ComputeResizedDimensions(
            targetWidth, targetHeight, _session.AspectRatio, _session.LockAspectRatio, chromeHeightDip: 58);
        Width = w;
        Height = h;
        if (!_isCaptureMode) BindAndRefreshThumbnail();
        UpdateMetaStrip();
    }

    public void ApplySnap()
    {
        if (!_session.SnapToEdges) return;
        var (snappedL, snappedT) = _pipService.ComputeSnappedPosition(Left, Top, Width, Height);
        Left = snappedL;
        Top = snappedT;
    }

    public void SetCropRegion(DwmPixelRect? crop)
    {
        var srcSize = _thumbnail.LastSourceSize.IsValid ? _thumbnail.LastSourceSize : (DwmPixelSize?)null;
        _pipService.UpdateCrop(_session.SessionId, crop, srcSize);
    }

    /// <summary>
    /// Controlled synthetic preview setup (never touches live OS windows or personal desktop).
    /// </summary>
    public void PrepareForCapture(ImageSource syntheticContent)
    {
        _isCaptureMode = true;
        ApplySessionToUi();
        SyntheticPipImage.Source = syntheticContent;
        SyntheticPipImage.Visibility = Visibility.Visible;
        StatusPlaceholder.Visibility = Visibility.Collapsed;
        if (_session.SourceCrop.HasValue && !_session.SourceCrop.Value.IsEmpty)
        {
            var c = _session.SourceCrop.Value;
            SyntheticCropBadgeText.Text = $"Crop {c.Width}×{c.Height} @ ({c.Left},{c.Top})";
            SyntheticCropBadge.Visibility = Visibility.Visible;
        }
        else
        {
            SyntheticCropBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void OnSessionUpdated(PipSessionModel updated)
    {
        if (updated.SessionId != _session.SessionId) return;
        void Apply()
        {
            ApplySessionToUi();
            ApplyClickThroughWin32(_session.ClickThrough);
            if (!_isCaptureMode) BindAndRefreshThumbnail();
        }
        if (Dispatcher.CheckAccess()) Apply();
        else Dispatcher.BeginInvoke(Apply);
    }

    private void OnSessionClosed(string sessionId, string reason)
    {
        if (sessionId != _session.SessionId) return;
        void DoClose()
        {
            _thumbnail.Unbind();
            try { Close(); } catch { }
        }
        if (Dispatcher.CheckAccess()) DoClose();
        else Dispatcher.BeginInvoke(DoClose);
    }

    private void OnLanguageChanged() => Dispatcher.BeginInvoke(ApplySessionToUi);

    private void ApplySessionToUi()
    {
        bool tr = LocalizationService.Instance.IsTurkish;
        SourceTitleText.Text = string.IsNullOrWhiteSpace(_session.SourceTitle)
            ? _session.SourceAppName
            : $"{_session.SourceAppName} — {_session.SourceTitle}";
        Topmost = _session.Topmost;
        Opacity = _session.Opacity;

        _suppressSlider = true;
        OpacitySlider.Value = _session.Opacity;
        _suppressSlider = false;

        var activeStyle = TryFindResource("SurfaceButtonStyle") as Style;
        var ghostStyle = TryFindResource("GhostButtonStyle") as Style;
        BtnCrop.Style = _session.SourceCrop.HasValue ? activeStyle : ghostStyle;
        BtnAspect.Style = _session.LockAspectRatio ? activeStyle : ghostStyle;
        BtnTopmost.Style = _session.Topmost ? activeStyle : ghostStyle;
        BtnClickThrough.Style = _session.ClickThrough ? activeStyle : ghostStyle;

        BtnCrop.ToolTip = tr ? "Bölge Kırp / Sıfırla" : "Crop Region / Reset";
        BtnAspect.ToolTip = tr ? "En-Boy Oranı Kilidi" : "Lock Aspect Ratio";
        BtnTopmost.ToolTip = tr ? "Her Zaman Üstte" : "Always on Top";
        BtnClickThrough.ToolTip = tr ? "Tıklama Geçirgen (Click-Through)" : "Click-Through Mode";
        BtnReturnSource.ToolTip = tr ? "Kaynak Pencereye Dön" : "Return to Source Window";
        BtnClosePip.ToolTip = tr ? "PiP Kapat" : "Close PiP";

        UpdateMetaStrip();
    }

    private void UpdateMetaStrip()
    {
        int pct = (int)Math.Round(_session.Opacity * 100);
        string cropStr = _session.SourceCrop.HasValue && !_session.SourceCrop.Value.IsEmpty
            ? $" · Crop {_session.SourceCrop.Value.Width}×{_session.SourceCrop.Value.Height}"
            : string.Empty;
        string ctStr = _session.ClickThrough ? " · ClickThrough" : string.Empty;
        string modeStr = _isCaptureMode ? "DWM Safe (Mock)" : (_thumbnail.IsActive ? "DWM Live" : "DWM Safe");
        PipMetaText.Text = $"{modeStr} · {pct}%{cropStr}{ctStr}";
    }

    private void ApplyClickThroughWin32(bool enable)
    {
        IsClickThroughApplied = enable;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        if (enable) exStyle |= NativeMethods.WS_EX_TRANSPARENT;
        else exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
    }

    private DwmPixelRect ComputeViewportPixels()
    {
        if (PipViewport.ActualWidth <= 4 || PipViewport.ActualHeight <= 4)
            return default;
        var src = PresentationSource.FromVisual(this);
        double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        var pt = PipViewport.TransformToAncestor(this).Transform(new Point(0, 0));
        return new DwmPixelRect(
            (int)Math.Round(pt.X * sx),
            (int)Math.Round(pt.Y * sy),
            (int)Math.Round((pt.X + PipViewport.ActualWidth) * sx),
            (int)Math.Round((pt.Y + PipViewport.ActualHeight) * sy));
    }

    private void PipViewport_LayoutUpdated(object? sender, EventArgs e)
    {
        if (IsVisible && !_isCaptureMode && _thumbnail.IsActive)
            BindAndRefreshThumbnail();
    }

    private void TopChrome_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.Button)
        {
            try { DragMove(); } catch { }
            ApplySnap();
        }
    }

    private void TopChrome_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => ApplySnap();

    private void ResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isResizing = true;
        _resizeStartScreen = PointToScreen(e.GetPosition(this));
        _resizeStartWidth = Width;
        _resizeStartHeight = Height;
        ResizeGrip.CaptureMouse();
        e.Handled = true;
    }

    private void ResizeGrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isResizing) return;
        var cur = PointToScreen(e.GetPosition(this));
        var src = PresentationSource.FromVisual(this);
        double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        double dx = (cur.X - _resizeStartScreen.X) / Math.Max(0.5, sx);
        double dy = (cur.Y - _resizeStartScreen.Y) / Math.Max(0.5, sy);
        ApplyResize(_resizeStartWidth + dx, _resizeStartHeight + dy);
    }

    private void ResizeGrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isResizing) return;
        _isResizing = false;
        ResizeGrip.ReleaseMouseCapture();
        ApplySnap();
        e.Handled = true;
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSlider || _pipService is null || _session is null) return;
        _pipService.UpdateSettings(_session.SessionId, opacity: e.NewValue);
    }

    private void BtnCrop_Click(object sender, RoutedEventArgs e)
    {
        // If already cropped, clicking toggles clear; otherwise opens safe crop selector dialog
        if (_session.SourceCrop.HasValue)
        {
            SetCropRegion(null);
            return;
        }

        var srcSize = _thumbnail.LastSourceSize.IsValid ? _thumbnail.LastSourceSize : new DwmPixelSize(1280, 720);
        var selector = new PipCropDialog(srcSize, _session.SourceTitle) { Owner = this };
        if (selector.ShowDialog() == true && selector.SelectedCrop.HasValue)
        {
            SetCropRegion(selector.SelectedCrop.Value);
        }
    }

    private void BtnAspect_Click(object sender, RoutedEventArgs e) =>
        _pipService.UpdateSettings(_session.SessionId, lockAspectRatio: !_session.LockAspectRatio);

    private void BtnTopmost_Click(object sender, RoutedEventArgs e) =>
        _pipService.UpdateSettings(_session.SessionId, topmost: !_session.Topmost);

    private void BtnClickThrough_Click(object sender, RoutedEventArgs e)
    {
        bool next = !_session.ClickThrough;
        _pipService.UpdateSettings(_session.SessionId, clickThrough: next);
        if (next)
        {
            StatusNotificationRequested?.Invoke(
                LocalizationService.Instance.IsTurkish
                    ? "PiP tıklama geçirgen (geri almak için Command Space: > pip normal)"
                    : "PiP click-through enabled (restore via Command Space: > pip normal)");
        }
    }

    private void BtnReturnSource_Click(object sender, RoutedEventArgs e) =>
        _pipService.ReturnToSource(_session.SessionId);

    private void BtnClosePip_Click(object sender, RoutedEventArgs e) =>
        _pipService.CloseSession(_session.SessionId, "UserClosed");

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _pipService.CloseSession(_session.SessionId, "UserClosed");
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _pipService.SessionUpdated -= OnSessionUpdated;
        _pipService.SessionClosed -= OnSessionClosed;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _thumbnail.Dispose();
        _pipService.CloseSession(_session.SessionId, "WindowClosed");
        base.OnClosed(e);
    }
}
