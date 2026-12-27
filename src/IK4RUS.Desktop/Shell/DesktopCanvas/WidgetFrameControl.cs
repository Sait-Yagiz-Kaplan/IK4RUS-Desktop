using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using IK4RUS.Desktop.Core.DesktopCanvas;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.DesignSystem.Themes;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

/// <summary>
/// Common contract for all V1.0 desktop widget views hosted inside WidgetFrameControl.
/// Every widget subscribes ONLY to centralized services in Ik4rusServiceHub (zero per-widget polling loops).
/// </summary>
public interface IWidgetView : IDisposable
{
    string InstanceId { get; }
    string WidgetTypeId { get; }
    FrameworkElement RootElement { get; }

    void ApplyConfig(WidgetInstanceConfig config);
    void ApplyTheme(ThemePalette palette, Brush? accentOverride);
    void Pause();
    void Resume();
}

/// <summary>
/// Lightweight, fault-isolated live widget view factory for Desktop Canvas (Section 6 & 7).
/// Phase 04 provides real live-bound foundation views for all 18 catalog widgets backed by
/// centralized Ik4rusServiceHub services; Phase 06 expands each into full multi-design specialized views.
/// </summary>
public sealed class WidgetViewFactory
{
    private readonly Ik4rusServiceHub _hub;

    public WidgetViewFactory(Ik4rusServiceHub hub)
    {
        _hub = hub;
    }

    public IWidgetView CreateView(WidgetInstanceConfig config) => BuiltInWidgetViews.Create(config, _hub);
}

/// <summary>
/// Fault-isolated WPF host frame wrapping any IWidgetView on the Desktop Canvas (Section 6.1 & 6.2).
/// - Renders per-widget customization: borderless transparent mode, scale, opacity, corner radius,
///   border thickness, shadow/glow, font family/scale, per-widget theme & accent overrides, click-through.
/// - Edit Mode Chrome (100% hidden when IsEditMode == false!):
///   selection outline, 8 interactive resize handles, live X/Y/W/H readout badge, and quick widget toolbar.
/// - Per-widget fault isolation: exceptions inside widget creation/update render a calm recovery banner
///   inside ONLY this frame and never crash sibling widgets or IK4RUS Desktop.
/// </summary>
public sealed class WidgetFrameControl : Grid, IDisposable
{
    private static readonly SolidColorBrush FrozenShadowOuterBrush = CreateFrozenBrush(Color.FromArgb(24, 0, 0, 0));
    private static readonly SolidColorBrush FrozenShadowInnerBrush = CreateFrozenBrush(Color.FromArgb(40, 0, 0, 0));

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private readonly Border _shadowOuter;
    private readonly Border _shadowInner;
    private readonly Border _surfaceBorder;
    private readonly DockPanel _surfaceLayout;
    private readonly TextBlock _customTitleBlock;
    private readonly ContentPresenter _contentHost;
    private readonly Border _editOutline;
    private readonly Grid _handlesLayer;
    private readonly Border _coordsBadge;
    private readonly TextBlock _coordsText;
    private readonly Border _miniToolbar;
    private readonly ScaleTransform _scaleTransform = new(1.0, 1.0);

    private readonly WidgetHostService _hostService;
    private readonly WidgetViewFactory _viewFactory;
    private WidgetInstanceConfig _config;
    private IWidgetView? _view;
    private bool _isEditMode;
    private bool _isSelected;
    private bool _isFaulted;
    private bool _disposed;

    // Drag tracking state (Edit Mode)
    private bool _isDragging;
    private Point _dragStartScreen;

    public string InstanceId => _config.InstanceId;
    public WidgetInstanceConfig Config => _config;
    public IWidgetView? HostedView => _view;
    public bool IsEditMode => _isEditMode;
    public bool IsSelected => _isSelected;
    public bool IsFaulted => _isFaulted;

    // Visual diagnostic accessors for automated verification
    public Visibility EditChromeVisibility => _editOutline.Visibility;
    public Visibility ResizeHandlesVisibility => _handlesLayer.Visibility;
    public Visibility ToolbarVisibility => _miniToolbar.Visibility;
    public Visibility CoordsBadgeVisibility => _coordsBadge.Visibility;

    public event Action<string, bool>? SelectedRequested;
    public event Action<string>? DragStarted;
    public event Action<string, double, double>? DragDeltaRequested;
    public event Action<string, Point>? DragCompletedAtScreen;
    public event Action<string>? DragCompleted;
    public event Action<string>? ResizeStarted;
    public event Action<string, ResizeHandleKind, double, double>? ResizeDeltaRequested;
    public event Action<string, string>? ToolbarActionRequested; // action: lock|clickthrough|duplicate|front|back|customize|delete|size-s|size-m|size-l|compact|group|ungroup|reset

    public WidgetFrameControl(
        WidgetInstanceConfig config,
        WidgetHostService hostService,
        WidgetViewFactory viewFactory,
        Func<WidgetInstanceConfig, IWidgetView>? customViewFactory = null)
    {
        _config = config.DeepClone(newInstanceId: false);
        _hostService = hostService;
        _viewFactory = viewFactory;
        ClipToBounds = false;
        RenderTransform = _scaleTransform;
        RenderTransformOrigin = new Point(0.5, 0.5);

        _shadowOuter = new Border
        {
            CornerRadius = new CornerRadius(_config.CornerRadius + 2),
            Background = FrozenShadowOuterBrush,
            Margin = new Thickness(-4, 3, -4, -7),
            IsHitTestVisible = false
        };
        _shadowInner = new Border
        {
            CornerRadius = new CornerRadius(_config.CornerRadius + 1),
            Background = FrozenShadowInnerBrush,
            Margin = new Thickness(-1, 1, -1, -3),
            IsHitTestVisible = false
        };
        Children.Add(_shadowOuter);
        Children.Add(_shadowInner);

        _surfaceBorder = new Border
        {
            CornerRadius = new CornerRadius(_config.CornerRadius),
            BorderThickness = new Thickness(_config.BorderThickness),
            Padding = new Thickness(14),
            SnapsToDevicePixels = true
        };

        _surfaceLayout = new DockPanel { LastChildFill = true };
        _customTitleBlock = new TextBlock
        {
            FontFamily = WidgetUiFactory.MonoFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = Visibility.Collapsed
        };
        DockPanel.SetDock(_customTitleBlock, Dock.Top);
        _contentHost = new ContentPresenter();
        _surfaceLayout.Children.Add(_customTitleBlock);
        _surfaceLayout.Children.Add(_contentHost);
        _surfaceBorder.Child = _surfaceLayout;
        var ctxMenu = BuildWidgetContextMenu();
        ContextMenu = ctxMenu;
        _surfaceBorder.ContextMenu = ctxMenu;
        Children.Add(_surfaceBorder);

        // Edit Mode selection outline (strictly Collapsed outside Edit Mode)
        _editOutline = new Border
        {
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(_config.CornerRadius + 2),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(-2)
        };
        Children.Add(_editOutline);

        // 8 Resize Handles (strictly Collapsed outside Edit Mode)
        _handlesLayer = new Grid { Visibility = Visibility.Collapsed };
        BuildResizeHandles();
        Children.Add(_handlesLayer);

        // Live X, Y · W×H coordinate readout badge (strictly Collapsed outside Edit Mode)
        _coordsText = new TextBlock
        {
            FontFamily = WidgetUiFactory.MonoFont,
            FontSize = 10
        };
        _coordsText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
        _coordsBadge = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2, 6, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, -24),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Child = _coordsText
        };
        _coordsBadge.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        _coordsBadge.SetResourceReference(Border.BorderBrushProperty, "PrimaryAccentBrush");
        Children.Add(_coordsBadge);

        // Floating Mini Widget Toolbar (strictly Collapsed outside Edit Mode)
        _miniToolbar = BuildMiniToolbar();
        Children.Add(_miniToolbar);

        // Drag interaction handlers (only active in Edit Mode)
        _surfaceBorder.MouseLeftButtonDown += OnSurfaceMouseDown;
        _surfaceBorder.MouseMove += OnSurfaceMouseMove;
        _surfaceBorder.MouseLeftButtonUp += OnSurfaceMouseUp;

        MountViewSafely(customViewFactory);
        ApplyConfig(_config);
    }

    private void MountViewSafely(Func<WidgetInstanceConfig, IWidgetView>? customFactory)
    {
        bool ok = _hostService.MountWidget(_config, () =>
        {
            _view = customFactory is not null ? customFactory(_config) : _viewFactory.CreateView(_config);
            _contentHost.Content = _view.RootElement;
            ThemeAwareTextAdapter.Apply(_view.RootElement);
            _isFaulted = false;
        });

        if (!ok || _view is null)
        {
            _isFaulted = true;
            _contentHost.Content = BuildFaultFallbackView(_config.WidgetTypeId, _hostService.LastError ?? "Widget initialization error");
        }
    }

    public void ApplyConfig(WidgetInstanceConfig config)
    {
        _config = config.DeepClone(newInstanceId: false);

        Width = _config.Width;
        Height = _config.Height;
        Opacity = _config.Opacity;
        _scaleTransform.ScaleX = _config.Scale;
        _scaleTransform.ScaleY = _config.Scale;
        Panel.SetZIndex(this, _config.ZIndex);

        var palette = ResolvePalette();
        Brush accentBrush = ResolveAccentBrush(palette);

        _surfaceBorder.CornerRadius = new CornerRadius(_config.CornerRadius);
        _surfaceBorder.Padding = _config.CompactMode ? new Thickness(8, 6, 8, 6) : new Thickness(14);
        _editOutline.CornerRadius = new CornerRadius(_config.CornerRadius + 2);

        if (_config.ShowTitle && !string.IsNullOrWhiteSpace(_config.CustomTitle))
        {
            _customTitleBlock.Text = _config.CustomTitle.Trim();
            _customTitleBlock.Foreground = accentBrush;
            _customTitleBlock.Visibility = Visibility.Visible;
        }
        else
        {
            _customTitleBlock.Visibility = Visibility.Collapsed;
        }

        if (!string.IsNullOrWhiteSpace(_config.FontFamily))
        {
            System.Windows.Documents.TextElement.SetFontFamily(_contentHost, ThemeService.ResolveFontFamily(_config.FontFamily));
        }
        else
        {
            _contentHost.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "FontPrimary");
        }

        double effectiveFontScale = Math.Clamp((palette.FontScale <= 0 ? 1.0 : palette.FontScale) * (_config.FontSizeScale <= 0 ? 1.0 : _config.FontSizeScale), 0.75, 1.45);
        System.Windows.Documents.TextElement.SetFontSize(_contentHost, Math.Round(12.0 * effectiveFontScale, 1));

        if (_config.BorderlessTransparent)
        {
            _shadowOuter.Visibility = Visibility.Collapsed;
            _shadowInner.Visibility = Visibility.Collapsed;
            _surfaceBorder.Background = Brushes.Transparent;
            _surfaceBorder.BorderBrush = Brushes.Transparent;
            _surfaceBorder.BorderThickness = new Thickness(0);
            _surfaceBorder.Effect = null;
        }
        else
        {
            var resolved = palette.Resolve();
            byte bgAlpha = resolved.IsLightTheme ? (byte)245 : (byte)236;
            _surfaceBorder.Background = CreateFrozenBrush(Color.FromArgb(bgAlpha, resolved.Surface.R, resolved.Surface.G, resolved.Surface.B));
            _surfaceBorder.BorderBrush = CreateFrozenBrush(resolved.Border);
            _surfaceBorder.BorderThickness = new Thickness(_config.BorderThickness);
            _surfaceBorder.Effect = null; // Zero per-widget GPU offscreen DropShadowEffect render targets

            if (_config.ShadowIntensityPercent > 0)
            {
                double scale = Math.Clamp(_config.ShadowIntensityPercent / 100.0, 0.0, 1.0) * (resolved.IsLightTheme ? 0.45 : 1.0);
                _shadowOuter.CornerRadius = new CornerRadius(_config.CornerRadius + 2);
                _shadowInner.CornerRadius = new CornerRadius(_config.CornerRadius + 1);
                _shadowOuter.Opacity = scale;
                _shadowInner.Opacity = scale;
                _shadowOuter.Visibility = Visibility.Visible;
                _shadowInner.Visibility = Visibility.Visible;
            }
            else
            {
                _shadowOuter.Visibility = Visibility.Collapsed;
                _shadowInner.Visibility = Visibility.Collapsed;
            }
        }

        // Click-through applies strictly outside Edit Mode
        IsHitTestVisible = _isEditMode || (_config.IsInteractive && !_config.ClickThrough);

        _coordsText.Text = $"{_config.X:F0}, {_config.Y:F0} · {_config.Width:F0}×{_config.Height:F0}" +
                           (_config.IsLocked ? " · LOCK" : string.Empty) +
                           (_config.ClickThrough ? " · PASS" : string.Empty);

        if (_view is not null && !_isFaulted)
        {
            var effectiveConfig = Math.Abs(effectiveFontScale - _config.FontSizeScale) > 0.001
                ? _config.DeepClone(newInstanceId: false)
                : _config;
            effectiveConfig.FontSizeScale = effectiveFontScale;

            bool ok = FaultIsolator.RunSafe(_config.InstanceId, () =>
            {
                _view.ApplyConfig(effectiveConfig);
                _view.ApplyTheme(palette, accentBrush);
                ThemeAwareTextAdapter.Apply(_view.RootElement);
            }, (id, ex) =>
            {
                _hostService.RecordWidgetFault(id, _config.WidgetTypeId, ex.Message);
                _isFaulted = true;
                _contentHost.Content = BuildFaultFallbackView(_config.WidgetTypeId, ex.Message);
            });
            if (!ok) _isFaulted = true;
        }

        UpdateEditChromeVisuals();
    }

    public void SetEditMode(bool isEditMode)
    {
        _isEditMode = isEditMode;
        IsHitTestVisible = _isEditMode || (_config.IsInteractive && !_config.ClickThrough);
        UpdateEditChromeVisuals();
    }

    public void SetSelected(bool selected)
    {
        _isSelected = selected;
        UpdateEditChromeVisuals();
    }

    public void Pause() => FaultIsolator.RunSafe(_config.InstanceId, () => _view?.Pause());
    public void Resume() => FaultIsolator.RunSafe(_config.InstanceId, () => _view?.Resume());

    private void UpdateEditChromeVisuals()
    {
        if (!_isEditMode)
        {
            // Section 6.1: ALL edit helper chrome MUST disappear completely when Edit Mode ends
            _editOutline.Visibility = Visibility.Collapsed;
            _handlesLayer.Visibility = Visibility.Collapsed;
            _coordsBadge.Visibility = Visibility.Collapsed;
            _miniToolbar.Visibility = Visibility.Collapsed;
            _surfaceBorder.Cursor = Cursors.Arrow;
            return;
        }

        var palette = ResolvePalette();
        var accent = ResolveAccentBrush(palette);
        var resolved = palette.Resolve();

        _editOutline.Visibility = Visibility.Visible;
        _editOutline.BorderBrush = _isSelected
            ? accent
            : new SolidColorBrush(resolved.Border);
        _editOutline.BorderThickness = new Thickness(_isSelected ? 1.8 : 1.0);

        _handlesLayer.Visibility = _isSelected && !_config.IsLocked ? Visibility.Visible : Visibility.Collapsed;
        _coordsBadge.Visibility = _isSelected ? Visibility.Visible : Visibility.Collapsed;
        _miniToolbar.Visibility = _isSelected ? Visibility.Visible : Visibility.Collapsed;
        _surfaceBorder.Cursor = _config.IsLocked ? Cursors.No : Cursors.SizeAll;
    }

    private void BuildResizeHandles()
    {
        (ResizeHandleKind Kind, HorizontalAlignment H, VerticalAlignment V, Cursor Cursor)[] specs =
        [
            (ResizeHandleKind.NorthWest, HorizontalAlignment.Left, VerticalAlignment.Top, Cursors.SizeNWSE),
            (ResizeHandleKind.North, HorizontalAlignment.Center, VerticalAlignment.Top, Cursors.SizeNS),
            (ResizeHandleKind.NorthEast, HorizontalAlignment.Right, VerticalAlignment.Top, Cursors.SizeNESW),
            (ResizeHandleKind.East, HorizontalAlignment.Right, VerticalAlignment.Center, Cursors.SizeWE),
            (ResizeHandleKind.SouthEast, HorizontalAlignment.Right, VerticalAlignment.Bottom, Cursors.SizeNWSE),
            (ResizeHandleKind.South, HorizontalAlignment.Center, VerticalAlignment.Bottom, Cursors.SizeNS),
            (ResizeHandleKind.SouthWest, HorizontalAlignment.Left, VerticalAlignment.Bottom, Cursors.SizeNESW),
            (ResizeHandleKind.West, HorizontalAlignment.Left, VerticalAlignment.Center, Cursors.SizeWE)
        ];

        foreach (var (kind, h, v, cursor) in specs)
        {
            var thumb = new Thumb
            {
                Width = 10,
                Height = 10,
                HorizontalAlignment = h,
                VerticalAlignment = v,
                Margin = new Thickness(-5),
                Cursor = cursor,
                BorderThickness = new Thickness(1.5)
            };
            thumb.SetResourceReference(Control.BackgroundProperty, "PrimaryAccentBrush");
            thumb.SetResourceReference(Control.BorderBrushProperty, "BackgroundBrush");
            thumb.DragStarted += (_, _) =>
            {
                if (_isEditMode && !_config.IsLocked)
                    ResizeStarted?.Invoke(_config.InstanceId);
            };
            thumb.DragDelta += (_, e) =>
            {
                if (_isEditMode && !_config.IsLocked)
                    ResizeDeltaRequested?.Invoke(_config.InstanceId, kind, e.HorizontalChange, e.VerticalChange);
            };
            _handlesLayer.Children.Add(thumb);
        }
    }

    private ContextMenu BuildWidgetContextMenu()
    {
        var menu = new ContextMenu();
        if (Application.Current?.TryFindResource("SmokedContextMenuStyle") is Style cmStyle)
            menu.Style = cmStyle;

        void Populate()
        {
            menu.Items.Clear();
            bool tr = Localization.LocalizationService.Instance.IsTurkish;
            MenuItem AddItem(string header, string action)
            {
                var mi = new MenuItem { Header = header };
                if (Application.Current?.TryFindResource("SmokedMenuItemStyle") is Style miStyle)
                    mi.Style = miStyle;
                mi.Click += (_, _) => ToolbarActionRequested?.Invoke(_config.InstanceId, action);
                menu.Items.Add(mi);
                return mi;
            }

            AddItem(tr ? "Özelleştir..." : "Customize...", "customize");
            AddItem(tr ? "Boyut: Küçük (S)" : "Size: Small (S)", "size-s");
            AddItem(tr ? "Boyut: Orta (M)" : "Size: Medium (M)", "size-m");
            AddItem(tr ? "Boyut: Büyük (L)" : "Size: Large (L)", "size-l");
            AddItem(_config.CompactMode
                ? (tr ? "Detaylı Görünüme Geç" : "Switch to Detailed Mode")
                : (tr ? "Kompakt Görünüme Geç" : "Switch to Compact Mode"), "compact");
            menu.Items.Add(new Separator());
            AddItem(_config.IsLocked ? (tr ? "Kilidi Aç" : "Unlock Position") : (tr ? "Konumu Kilitle" : "Lock Position"), "lock");
            AddItem(_config.ClickThrough ? (tr ? "Tıklama Geçirgenliğini Kapat" : "Disable Click-Through") : (tr ? "Tıklama Geçirgen (Click-Through)" : "Enable Click-Through"), "clickthrough");
            AddItem(tr ? "Çoğalt" : "Duplicate", "duplicate");
            AddItem(tr ? "Öne Getir" : "Bring to Front", "front");
            AddItem(tr ? "Arkaya Gönder" : "Send to Back", "back");
            if (!string.IsNullOrWhiteSpace(_config.GroupId))
                AddItem(tr ? "Grubu Çöz" : "Ungroup", "ungroup");
            else
                AddItem(tr ? "Seçilileri Grupla" : "Group Selected", "group");
            menu.Items.Add(new Separator());
            AddItem(tr ? "Varsayılana Sıfırla" : "Reset Defaults", "reset");
            AddItem(tr ? "Widget'ı Kaldır" : "Remove Widget", "delete");
        }

        Populate();
        menu.Opened += (_, _) => Populate();
        return menu;
    }

    private Border BuildMiniToolbar()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        bool tr = Localization.LocalizationService.Instance.IsTurkish;
        (string Label, string Tip, string Action)[] buttons =
        [
            ("L", tr ? "Kilitle / Kilidi Aç" : "Lock / Unlock", "lock"),
            ("P", tr ? "Tıklama Geçirgen" : "Click-Through", "clickthrough"),
            ("+", tr ? "Çoğalt" : "Duplicate", "duplicate"),
            ("^", tr ? "Öne Getir" : "Bring Front", "front"),
            ("v", tr ? "Arkaya Gönder" : "Send Back", "back"),
            ("*", tr ? "Özelleştir" : "Customize", "customize"),
            ("x", tr ? "Sil" : "Delete", "delete")
        ];

        foreach (var (label, tip, act) in buttons)
        {
            var btn = new Button
            {
                Content = label,
                ToolTip = tip,
                Width = 22,
                Height = 20,
                Margin = new Thickness(1, 0, 1, 0),
                Padding = new Thickness(0),
                FontSize = 10,
                FontFamily = WidgetUiFactory.MonoFont,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            btn.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
            btn.SetResourceReference(Control.BackgroundProperty, "ElevatedSurfaceBrush");
            string actionCopy = act;
            btn.Click += (_, e) =>
            {
                e.Handled = true;
                ToolbarActionRequested?.Invoke(_config.InstanceId, actionCopy);
            };
            panel.Children.Add(btn);
        }

        var bar = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(4, 2, 4, 2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -28, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = panel
        };
        bar.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        bar.SetResourceReference(Border.BorderBrushProperty, "PrimaryAccentBrush");
        return bar;
    }

    private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isEditMode) return;
        bool additive = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
        SelectedRequested?.Invoke(_config.InstanceId, additive);
        e.Handled = true;

        if (_config.IsLocked) return;
        _isDragging = true;
        _dragStartScreen = PointToScreen(e.GetPosition(this));
        _surfaceBorder.CaptureMouse();
        DragStarted?.Invoke(_config.InstanceId);
    }

    private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging || !_isEditMode) return;
        var cur = PointToScreen(e.GetPosition(this));
        double dx = cur.X - _dragStartScreen.X;
        double dy = cur.Y - _dragStartScreen.Y;
        if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1) return;
        _dragStartScreen = cur;
        DragDeltaRequested?.Invoke(_config.InstanceId, dx, dy);
    }

    private void OnSurfaceMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        _surfaceBorder.ReleaseMouseCapture();
        Point screenEnd = PointToScreen(e.GetPosition(this));
        DragCompletedAtScreen?.Invoke(_config.InstanceId, screenEnd);
        DragCompleted?.Invoke(_config.InstanceId);
    }

    private ThemePalette ResolvePalette() =>
        ThemeManager.Instance.ResolvePaletteForWidget(_config.ThemeOverrideId, _config.MonitorDevice);

    private Brush ResolveAccentBrush(ThemePalette palette)
    {
        if (!string.IsNullOrWhiteSpace(_config.AccentHexOverride))
        {
            var c = ParseColorOr(_config.AccentHexOverride, Color.FromRgb(181, 245, 162));
            return new SolidColorBrush(c);
        }
        return new SolidColorBrush(ParseColorOr(palette.PrimaryAccent, Color.FromRgb(181, 245, 162)));
    }

    private static Color ParseColorOr(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return fallback; }
    }

    private static UIElement BuildFaultFallbackView(string widgetTypeId, string message)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = $"WIDGET ISOLATED · {widgetTypeId.ToUpperInvariant()}",
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(235, 111, 117))
        });
        stack.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(168, 181, 172))
        });
        return stack;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _surfaceBorder.MouseLeftButtonDown -= OnSurfaceMouseDown;
        _surfaceBorder.MouseMove -= OnSurfaceMouseMove;
        _surfaceBorder.MouseLeftButtonUp -= OnSurfaceMouseUp;
        FaultIsolator.RunSafe(_config.InstanceId, () => _view?.Dispose());
        _hostService.UnmountWidget(_config.InstanceId);
        _view = null;
    }
}

// ==================== GENERIC FALLBACK VIEW (THEME-AWARE) ====================

internal sealed class GenericServiceWidgetView : IWidgetView
{
    private readonly StackPanel _root = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title;
    private readonly TextBlock _subtitle;

    public string InstanceId { get; }
    public string WidgetTypeId { get; }
    public FrameworkElement RootElement => _root;

    public GenericServiceWidgetView(WidgetInstanceConfig config, Ik4rusServiceHub hub)
    {
        InstanceId = config.InstanceId;
        WidgetTypeId = config.WidgetTypeId;
        hub.WidgetRegistry.TryGet(config.WidgetTypeId, out var desc);

        _title = new TextBlock
        {
            Text = desc?.DisplayNameTr ?? config.WidgetTypeId,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold
        };
        _subtitle = new TextBlock
        {
            Text = desc is not null ? $"{desc.Category} · {desc.UpdatePolicy}" : "IK4RUS Widget",
            FontSize = 11,
            Margin = new Thickness(0, 4, 0, 0)
        };
        _root.Children.Add(_title);
        _root.Children.Add(_subtitle);
        ApplyTheme(ThemeManager.Instance.SelectedTheme.Palette, null);
    }

    public void ApplyConfig(WidgetInstanceConfig config) => _title.FontSize = 14 * config.FontSizeScale;
    public void ApplyTheme(ThemePalette palette, Brush? accentOverride)
    {
        var t = new WidgetThemeBrushes(palette, accentOverride);
        _title.Foreground = t.PrimaryText;
        _subtitle.Foreground = t.Accent;
    }
    public void Pause() { }
    public void Resume() { }
    public void Dispose() { }
}
