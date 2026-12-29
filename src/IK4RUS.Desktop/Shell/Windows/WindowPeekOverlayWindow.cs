using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.Core.Windows;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Windows;

/// <summary>
/// Focusless, non-activating live DWM thumbnail preview overlay for V3.0 Window Peek (Feature #7).
/// - Strict WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW; ShowActivated = false; Focusable = false.
/// - Reuses V2 DwmThumbnailSession (never calls GDI/BitBlt fallback capture).
/// - Never binds DWM thumbnail for DRM/protected windows; displays honest protected-content card instead.
/// - Deterministic cleanup of DWM thumbnail handle on hide, close, protected block, gaming/fullscreen, or dispose.
/// </summary>
public sealed class WindowPeekOverlayWindow : Window, IDisposable
{
    private readonly DwmThumbnailSession _dwmSession;
    private readonly Border _cardRoot = new();
    private readonly TextBlock _appBadgeText = new();
    private readonly TextBlock _titleText = new();
    private readonly TextBlock _monitorMetaText = new();
    private readonly Border _viewportHost = new();
    private readonly Image _syntheticPreviewImage = new();
    private readonly StackPanel _blockedPanel = new();
    private readonly TextBlock _blockedTitle = new();
    private readonly TextBlock _blockedBody = new();
    private readonly TextBlock _footerHint = new();
    private WindowPeekSnapshot? _lastSnapshot;
    private bool _disposed;

    public bool IsLiveDwmBound => _dwmSession.IsActive;
    public IntPtr BoundSourceHwnd => _dwmSession.SourceHwnd;
    public bool IsProtectedCardVisible => _blockedPanel.Visibility == Visibility.Visible;
    public string DisplayedTitle => _titleText.Text;
    public string DisplayedStatusBody => _blockedBody.Text;

    public WindowPeekOverlayWindow(IDwmThumbnailBackend? dwmBackend = null)
    {
        _dwmSession = new DwmThumbnailSession(dwmBackend);

        Title = "IK4RUS Window Peek";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;
        Width = 360;
        Height = 224;

        BuildVisualTree();

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd, noActivate: true);
        };

        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    private void BuildVisualTree()
    {
        var outer = new Grid { Margin = new Thickness(8) };

        // Subtle elevation backdrop (zero GPU shader cost)
        outer.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(15),
            Background = new SolidColorBrush(Color.FromArgb(0x28, 0, 0, 0)),
            Margin = new Thickness(-2, 2, -2, -4),
            IsHitTestVisible = false
        });

        _cardRoot.CornerRadius = new CornerRadius(13);
        _cardRoot.BorderThickness = new Thickness(1);
        _cardRoot.ClipToBounds = true;
        _cardRoot.SetResourceReference(Border.BackgroundProperty, "SmokedSurfaceBrush");
        _cardRoot.SetResourceReference(Border.BorderBrushProperty, "SpecularBorderBrush");

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Header row
        var header = new Grid { Margin = new Thickness(10, 8, 10, 6) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var appBadge = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        appBadge.SetResourceReference(Border.BackgroundProperty, "AccentWashBrush");
        appBadge.SetResourceReference(Border.BorderBrushProperty, "AccentRimBrush");
        _appBadgeText.FontSize = 10;
        _appBadgeText.FontWeight = FontWeights.SemiBold;
        _appBadgeText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _appBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        appBadge.Child = _appBadgeText;
        Grid.SetColumn(appBadge, 0);
        header.Children.Add(appBadge);

        _titleText.FontSize = 12;
        _titleText.FontWeight = FontWeights.SemiBold;
        _titleText.TextTrimming = TextTrimming.CharacterEllipsis;
        _titleText.VerticalAlignment = VerticalAlignment.Center;
        _titleText.SetResourceReference(TextBlock.FontFamilyProperty, "FontPrimary");
        _titleText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
        Grid.SetColumn(_titleText, 1);
        header.Children.Add(_titleText);

        _monitorMetaText.FontSize = 10;
        _monitorMetaText.Margin = new Thickness(8, 0, 0, 0);
        _monitorMetaText.VerticalAlignment = VerticalAlignment.Center;
        _monitorMetaText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _monitorMetaText.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        Grid.SetColumn(_monitorMetaText, 2);
        header.Children.Add(_monitorMetaText);

        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        // Live DWM viewport
        _viewportHost.Margin = new Thickness(10, 0, 10, 6);
        _viewportHost.CornerRadius = new CornerRadius(9);
        _viewportHost.BorderThickness = new Thickness(1);
        _viewportHost.ClipToBounds = true;
        _viewportHost.SetResourceReference(Border.BackgroundProperty, "RecessedBrush");
        _viewportHost.SetResourceReference(Border.BorderBrushProperty, "HairlineFaintBrush");

        var vpGrid = new Grid();
        _syntheticPreviewImage.Stretch = Stretch.Uniform;
        _syntheticPreviewImage.Visibility = Visibility.Collapsed;
        vpGrid.Children.Add(_syntheticPreviewImage);

        _blockedPanel.HorizontalAlignment = HorizontalAlignment.Center;
        _blockedPanel.VerticalAlignment = VerticalAlignment.Center;
        _blockedPanel.Margin = new Thickness(14);
        _blockedPanel.Visibility = Visibility.Collapsed;

        _blockedTitle.FontSize = 12;
        _blockedTitle.FontWeight = FontWeights.SemiBold;
        _blockedTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _blockedTitle.TextAlignment = TextAlignment.Center;
        _blockedTitle.SetResourceReference(TextBlock.FontFamilyProperty, "FontPrimary");
        _blockedTitle.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");

        _blockedBody.FontSize = 10.5;
        _blockedBody.Margin = new Thickness(0, 4, 0, 0);
        _blockedBody.TextWrapping = TextWrapping.Wrap;
        _blockedBody.TextAlignment = TextAlignment.Center;
        _blockedBody.SetResourceReference(TextBlock.FontFamilyProperty, "FontPrimary");
        _blockedBody.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");

        _blockedPanel.Children.Add(_blockedTitle);
        _blockedPanel.Children.Add(_blockedBody);
        vpGrid.Children.Add(_blockedPanel);

        _viewportHost.Child = vpGrid;
        Grid.SetRow(_viewportHost, 1);
        grid.Children.Add(_viewportHost);

        // Footer hint
        _footerHint.FontSize = 9.5;
        _footerHint.Margin = new Thickness(10, 0, 10, 7);
        _footerHint.TextTrimming = TextTrimming.CharacterEllipsis;
        _footerHint.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        _footerHint.SetResourceReference(TextBlock.ForegroundProperty, "InactiveBrush");
        Grid.SetRow(_footerHint, 2);
        grid.Children.Add(_footerHint);

        _cardRoot.Child = grid;
        outer.Children.Add(_cardRoot);
        Content = outer;
    }

    public void ApplyPanelOpacity(double opacity)
    {
        _cardRoot.Opacity = Math.Clamp(opacity, 0.78, 1.0);
    }

    /// <summary>
    /// Applies a WindowPeekSnapshot without showing or activating a desktop window (ideal for headless/offscreen tests).
    /// When bindLiveDwm is true and a valid destination HWND is provided, registers/updates the live DWM thumbnail
    /// ONLY if IsDwmLivePermitted is true.
    /// </summary>
    public void ApplySnapshot(
        WindowPeekSnapshot snapshot,
        WindowPeekConfig config,
        bool showWindowOnDesktop = false,
        IntPtr? overrideDestinationHwnd = null)
    {
        if (_disposed) return;
        _lastSnapshot = snapshot;

        if (!snapshot.IsOverlayVisible || snapshot.TargetWindow is null)
        {
            HideOverlay();
            return;
        }

        var win = snapshot.TargetWindow;
        bool tr = LocalizationService.Instance.IsTurkish;

        if (snapshot.Placement is { } place)
        {
            Width = place.WidthDip;
            Height = place.HeightDip;
            Left = place.LeftDip;
            Top = place.TopDip;
        }

        _appBadgeText.Text = win.DisplayAppName;
        _titleText.Text = config.ShowWindowMetadata ? win.Title : win.DisplayAppName;

        string stateTag = win.WindowState switch
        {
            TrackedWindowState.Minimized => tr ? "Simge" : "Min",
            TrackedWindowState.Maximized => tr ? "Tam" : "Max",
            _ => string.Empty
        };
        _monitorMetaText.Text = config.ShowWindowMetadata
            ? (string.IsNullOrEmpty(stateTag) ? win.MonitorLabel : $"{stateTag} · {win.MonitorLabel}")
            : string.Empty;

        string cyclePart = snapshot.CycleCount > 1 && snapshot.CycleIndex >= 0
            ? $"{snapshot.CycleIndex + 1}/{snapshot.CycleCount} · "
            : string.Empty;
        _footerHint.Text = tr
            ? $"{cyclePart}Odaksız DWM önizleme · {config.ShortcutModifiers}+{config.ShortcutKey} değiştir · Esc kapat"
            : $"{cyclePart}Focusless DWM preview · {config.ShortcutModifiers}+{config.ShortcutKey} cycle · Esc dismiss";

        if (snapshot.Status == WindowPeekStatus.ProtectedBlocked || win.IsProtectedContent)
        {
            // Strict policy: ALWAYS unbind DWM thumbnail for protected/DRM windows!
            _dwmSession.Unbind();
            _syntheticPreviewImage.Source = null;
            _syntheticPreviewImage.Visibility = Visibility.Collapsed;
            _blockedTitle.Text = tr ? "Korumalı Pencere (DRM)" : "Protected Window (DRM)";
            _blockedBody.Text = tr
                ? "Bu pencere içerik koruma (WDA) veya doğrulanamayan erişim ilkesi altında. Canlı önizleme atlandı."
                : "This window is marked protected (WDA) or unverifiable. Live preview is blocked by policy.";
            _blockedPanel.Visibility = Visibility.Visible;
        }
        else if (snapshot.Status == WindowPeekStatus.Unavailable)
        {
            _dwmSession.Unbind();
            _syntheticPreviewImage.Source = null;
            _syntheticPreviewImage.Visibility = Visibility.Collapsed;
            _blockedTitle.Text = tr ? "DWM Önizleme Kullanılamıyor" : "DWM Preview Unavailable";
            _blockedBody.Text = tr
                ? "Masaüstü Pencere Yöneticisi (DWM) canlı küçük resmi şu anda kullanılamıyor."
                : "Desktop Window Manager (DWM) live thumbnail is currently unavailable.";
            _blockedPanel.Visibility = Visibility.Visible;
        }
        else
        {
            _blockedPanel.Visibility = Visibility.Collapsed;
            if (win.SyntheticPreview is not null)
            {
                _syntheticPreviewImage.Source = win.SyntheticPreview;
                _syntheticPreviewImage.Visibility = Visibility.Visible;
            }
            else
            {
                _syntheticPreviewImage.Source = null;
                _syntheticPreviewImage.Visibility = Visibility.Collapsed;
            }

            if (showWindowOnDesktop && !IsVisible)
            {
                // ShowActivated = false guarantees zero focus stealing!
                Show();
            }

            IntPtr destHwnd = overrideDestinationHwnd ?? new WindowInteropHelper(this).Handle;
            if (destHwnd != IntPtr.Zero && snapshot.IsDwmLivePermitted)
            {
                if (_dwmSession.Bind(destHwnd, win.Hwnd))
                {
                    var vpRect = ComputeViewportPixelRect(destHwnd);
                    _dwmSession.Update(
                        vpRect,
                        sourceCrop: null,
                        opacity: 255,
                        visible: true,
                        preserveAspectRatio: true,
                        sourceClientAreaOnly: config.SourceClientAreaOnly);
                }
                else
                {
                    // DWM registration refused/failed -> honest unavailable card, ZERO fallback capture
                    _blockedTitle.Text = tr ? "Canlı DWM Önizleme Alınamadı" : "Live DWM Thumbnail Refused";
                    _blockedBody.Text = tr
                        ? $"DWM izin vermedi (HR=0x{_dwmSession.LastHResult:X8}). Alternatif yakalama yapılmaz."
                        : $"DWM did not permit thumbnail (HR=0x{_dwmSession.LastHResult:X8}). No fallback capture performed.";
                    _blockedPanel.Visibility = Visibility.Visible;
                }
            }
        }

        if (showWindowOnDesktop && !IsVisible && snapshot.IsOverlayVisible)
            Show();
    }

    public void HideOverlay()
    {
        _dwmSession.Unbind();
        _syntheticPreviewImage.Source = null;
        _syntheticPreviewImage.Visibility = Visibility.Collapsed;
        if (IsVisible) Hide();
    }

    private DwmPixelRect ComputeViewportPixelRect(IntPtr destHwnd)
    {
        try
        {
            var src = PresentationSource.FromVisual(this);
            double scaleX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double scaleY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            if (_viewportHost.ActualWidth > 10 && _viewportHost.ActualHeight > 10)
            {
                var pt = _viewportHost.TransformToAncestor(this).Transform(new Point(0, 0));
                int l = (int)Math.Round(pt.X * scaleX);
                int t = (int)Math.Round(pt.Y * scaleY);
                int r = (int)Math.Round((pt.X + _viewportHost.ActualWidth) * scaleX);
                int b = (int)Math.Round((pt.Y + _viewportHost.ActualHeight) * scaleY);
                if (r > l && b > t)
                    return new DwmPixelRect(l, t, r, b);
            }
        }
        catch { }

        // Deterministic fallback bounds for headless/offscreen tests where PresentationSource is null
        int w = Math.Max(120, (int)Math.Round(Width - 36));
        int h = Math.Max(80, (int)Math.Round(Height - 72));
        return new DwmPixelRect(18, 42, 18 + w, 42 + h);
    }

    private void OnLanguageChanged()
    {
        if (!_disposed && _lastSnapshot is not null && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(() =>
            {
                if (_lastSnapshot is not null)
                    ApplySnapshot(_lastSnapshot, new WindowPeekConfig(), showWindowOnDesktop: false);
            });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _dwmSession.Dispose();
        if (IsVisible) Hide();
    }
}
