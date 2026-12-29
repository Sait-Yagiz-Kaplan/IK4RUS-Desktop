using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IK4RUS.Desktop.Core.DesktopCanvas;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;
using IK4RUS.Desktop.Core.Win32;
using IK4RUS.Desktop.DesignSystem.Themes;
using IK4RUS.Desktop.Localization;
using Microsoft.Win32;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

/// <summary>
/// Per-monitor transparent Desktop Canvas surface hosting live IK4RUS widgets behind normal apps
/// and providing full Edit Mode chrome (grid snapping, alignment guides, marquee selection,
/// widget library drawer, and per-widget inspector) when Alt+Shift+E is active (Section 6).
/// </summary>
public sealed class DesktopCanvasWindow : Window, IDisposable
{
    public const string GalleryDragDataFormat = "IK4RUS.Desktop.GalleryWidgetDrag";

    private readonly MonitorInfoModel _monitor;
    private readonly DesktopCanvasController _controller;
    private readonly Ik4rusServiceHub _hub;
    private readonly WidgetViewFactory _viewFactory;
    private readonly DesktopLayerHost _layerHost;

    private readonly Grid _rootGrid;
    private readonly Canvas _widgetCanvas;
    private readonly Canvas _guidesCanvas;
    private readonly Rectangle _marqueeRect;
    private readonly Border _dropPreviewBorder;
    private readonly TextBlock _dropPreviewLabel;
    private readonly Border _editHudBar;
    private readonly Border _libraryDrawer;
    private readonly Border _inspectorDrawer;
    private readonly TextBlock _hudStatusText;
    private readonly StackPanel _inspectorContent;
    private Button? _hudAddWidgetBtn;
    private Button? _hudGridBtn;
    private Button? _hudGroupBtn;
    private Button? _hudDistHBtn;
    private Button? _hudDistVBtn;
    private Button? _hudUndoBtn;
    private Button? _hudRedoBtn;
    private Button? _hudSnapBtn;
    private Button? _hudExportBtn;
    private Button? _hudImportBtn;
    private Button? _hudDoneBtn;
    private ComboBox? _hudLayoutCombo;
    private TextBlock? _galleryHeaderText;
    private TextBlock? _gallerySizeLabel;
    private Button? _gallerySizeSBtn;
    private Button? _gallerySizeMBtn;
    private Button? _gallerySizeLBtn;
    private TextBox? _gallerySearchBox;
    private Button? _galleryTabCatalogBtn;
    private Button? _galleryTabActiveBtn;
    private bool _galleryShowingActiveTab;
    private string _galleryCategoryFilter = "All";
    private Action? _refreshGalleryAction;
    private string? _activeInspectorWidgetId;
    private bool _syncingLayoutCombo;

    private readonly Dictionary<string, WidgetFrameControl> _frames = new(StringComparer.OrdinalIgnoreCase);

    private bool _isMarqueeSelecting;
    private Point _marqueeOrigin;
    private bool _disposed;

    public string MonitorDeviceName => _monitor.DeviceName;
    public DesktopLayerHost LayerHost => _layerHost;
    public IReadOnlyDictionary<string, WidgetFrameControl> MountedFrames => _frames;
    public Visibility EditHudVisibility => _editHudBar.Visibility;
    public Visibility LibraryDrawerVisibility => _libraryDrawer.Visibility;
    public Visibility InspectorDrawerVisibility => _inspectorDrawer.Visibility;
    public Visibility DropPreviewVisibility => _dropPreviewBorder.Visibility;
    public int RenderedAlignmentGuideCount => _guidesCanvas.Children.Count;
    public Border EditHudBarElement => _editHudBar;
    public Border LibraryDrawerElement => _libraryDrawer;
    public Border InspectorDrawerElement => _inspectorDrawer;
    public string HudStatusTextValue => _hudStatusText.Text;

    public void OpenInspectorForWidget(string instanceId)
    {
        PopulateInspector(instanceId);
        _inspectorDrawer.Visibility = Visibility.Visible;
    }

    public event Action? ExitEditModeRequested;

    public DesktopCanvasWindow(
        MonitorInfoModel monitor,
        DesktopCanvasController controller,
        Ik4rusServiceHub hub,
        WidgetViewFactory viewFactory)
    {
        _monitor = monitor;
        _controller = controller;
        _hub = hub;
        _viewFactory = viewFactory;
        _layerHost = new DesktopLayerHost(this);

        Title = $"IK4RUS Desktop Canvas ({monitor.ShortDisplayName})";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;

        Left = monitor.DipLeft;
        Top = monitor.DipTop;
        Width = monitor.WorkDipWidth;
        Height = monitor.WorkDipHeight;

        _rootGrid = new Grid { Background = Brushes.Transparent, AllowDrop = true };
        _widgetCanvas = new Canvas { ClipToBounds = false };
        _guidesCanvas = new Canvas { IsHitTestVisible = false, Visibility = Visibility.Collapsed };

        _marqueeRect = new Rectangle
        {
            StrokeThickness = 1,
            StrokeDashArray = [4, 3],
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        _marqueeRect.SetResourceReference(Shape.StrokeProperty, "PrimaryAccentBrush");
        _marqueeRect.SetResourceReference(Shape.FillProperty, "AccentWashBrush");
        _guidesCanvas.Children.Add(_marqueeRect);

        _dropPreviewLabel = new TextBlock
        {
            FontFamily = WidgetUiFactory.MonoFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(8)
        };
        _dropPreviewLabel.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        _dropPreviewBorder = new Border
        {
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(14),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = _dropPreviewLabel
        };
        _dropPreviewBorder.SetResourceReference(Border.BorderBrushProperty, "PrimaryAccentBrush");
        _dropPreviewBorder.SetResourceReference(Border.BackgroundProperty, "AccentWashBrush");
        _guidesCanvas.Children.Add(_dropPreviewBorder);

        _hudStatusText = new TextBlock
        {
            FontFamily = WidgetUiFactory.MonoFont,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 12, 0),
            Text = $"EDIT MODE · {monitor.ShortDisplayName}"
        };
        _hudStatusText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");

        _editHudBar = BuildEditHudBar();
        _libraryDrawer = BuildWidgetLibraryDrawer();
        _inspectorContent = new StackPanel();
        _inspectorDrawer = BuildInspectorDrawer(_inspectorContent);

        _rootGrid.Children.Add(_widgetCanvas);
        _rootGrid.Children.Add(_guidesCanvas);
        _rootGrid.Children.Add(_editHudBar);
        _rootGrid.Children.Add(_libraryDrawer);
        _rootGrid.Children.Add(_inspectorDrawer);
        Content = _rootGrid;

        _rootGrid.MouseLeftButtonDown += OnCanvasMouseDown;
        _rootGrid.MouseMove += OnCanvasMouseMove;
        _rootGrid.MouseLeftButtonUp += OnCanvasMouseUp;
        _rootGrid.DragOver += OnCanvasDragOver;
        _rootGrid.DragLeave += OnCanvasDragLeave;
        _rootGrid.Drop += OnCanvasDrop;
        KeyDown += OnCanvasKeyDown;

        SourceInitialized += (_, _) =>
        {
            PositionExactMonitorWorkArea();
            _layerHost.Attach(initialEditMode: _controller.IsEditMode, clickThrough: false);
            _layerHost.ExplorerRestarted += () => _hub.DesktopIntegration.NotifyExplorerRestarted();
            _layerHost.DisplayTopologyChanged += () => _hub.DesktopIntegration.NotifyTopologyChanged();
        };

        _controller.SelectionChanged += SyncSelectionVisuals;
        _controller.GuidesChanged += RenderGuides;
        _controller.CanvasUpdated += OnCanvasUpdated;
        ThemeManager.Instance.PaletteApplied += OnThemePaletteApplied;
        ThemeManager.Instance.FavoritesOrOverridesChanged += OnMonitorOverridesChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        RebuildWidgets();
        ApplyEditMode(_controller.IsEditMode);
        RefreshLocalizedChrome();
        SyncHudControlsState();
    }

    public void PositionExactMonitorWorkArea()
    {
        var helper = new System.Windows.Interop.WindowInteropHelper(this);
        if (helper.Handle != IntPtr.Zero)
        {
            NativeMethods.MoveWindowPhysicalPixels(
                helper.Handle,
                _monitor.WorkLeft,
                _monitor.WorkTop,
                _monitor.WorkWidth,
                _monitor.WorkHeight,
                resize: true,
                activate: false);
        }
        else
        {
            Left = _monitor.DipLeft;
            Top = _monitor.DipTop;
            Width = _monitor.WorkDipWidth;
            Height = _monitor.WorkDipHeight;
        }
    }

    public void ApplyEditMode(bool isEditMode)
    {
        if (_disposed) return;

        _layerHost.SetEditMode(isEditMode);
        _rootGrid.Background = isEditMode
            ? new SolidColorBrush(Color.FromArgb(34, 10, 14, 12))
            : Brushes.Transparent;

        _editHudBar.Visibility = isEditMode ? Visibility.Visible : Visibility.Collapsed;
        _guidesCanvas.Visibility = isEditMode ? Visibility.Visible : Visibility.Collapsed;

        if (!isEditMode)
        {
            _libraryDrawer.Visibility = Visibility.Collapsed;
            _inspectorDrawer.Visibility = Visibility.Collapsed;
            HideDropPreview();
            ClearGuideLinesOnly();
        }
        else
        {
            RefreshLayoutSnapshotCombo();
            SyncHudControlsState();
        }

        foreach (var frame in _frames.Values)
            frame.SetEditMode(isEditMode);

        SyncSelectionVisuals();
    }

    public void RebuildWidgets(string? activeProfileId = null)
    {
        if (_disposed) return;

        var desired = _controller.GetWidgetsForMonitor(_monitor.DeviceName, activeProfileId);
        var desiredIds = desired.Select(w => w.InstanceId).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Remove widgets no longer on this monitor
        foreach (string staleId in _frames.Keys.Where(id => !desiredIds.Contains(id)).ToList())
        {
            var oldFrame = _frames[staleId];
            _widgetCanvas.Children.Remove(oldFrame);
            oldFrame.Dispose();
            _frames.Remove(staleId);
        }

        // Add or update existing widgets
        foreach (var cfg in desired)
        {
            if (!_frames.TryGetValue(cfg.InstanceId, out var frame))
            {
                frame = CreateWiredFrame(cfg);
                _frames[cfg.InstanceId] = frame;
                _widgetCanvas.Children.Add(frame);
            }
            else
            {
                frame.ApplyConfig(cfg);
            }

            Canvas.SetLeft(frame, cfg.X);
            Canvas.SetTop(frame, cfg.Y);
            frame.SetEditMode(_controller.IsEditMode);
            frame.SetSelected(_controller.SelectedWidgetIds.Contains(cfg.InstanceId));
        }
    }

    public void PauseAllWidgets()
    {
        foreach (var f in _frames.Values) f.Pause();
    }

    public void ResumeAllWidgets()
    {
        foreach (var f in _frames.Values) f.Resume();
    }

    private WidgetFrameControl CreateWiredFrame(WidgetInstanceConfig cfg)
    {
        var frame = new WidgetFrameControl(cfg, _hub.WidgetHost, _viewFactory);
        frame.SelectedRequested += (id, additive) =>
        {
            _controller.SelectWidget(id, additive);
            if (_inspectorDrawer.Visibility == Visibility.Visible)
                PopulateInspector(id);
        };
        frame.DragStarted += _ => _controller.RecordUndoCheckpoint();
        frame.DragDeltaRequested += (id, dx, dy) =>
        {
            double dpi = _monitor.ScaleX > 0 ? _monitor.ScaleX : 1.0;
            _controller.MoveWidget(id, dx / dpi, dy / dpi, snapToGrid: true, recordUndo: false);
        };
        frame.DragCompletedAtScreen += (id, screenPt) =>
        {
            double dpi = _monitor.ScaleX > 0 ? _monitor.ScaleX : 1.0;
            double vX = screenPt.X / dpi;
            double vY = screenPt.Y / dpi;
            bool outsideCurrent = vX < _monitor.DipLeft || vX > _monitor.DipLeft + _monitor.DipWidth ||
                                  vY < _monitor.DipTop || vY > _monitor.DipTop + _monitor.DipHeight;
            if (outsideCurrent && _controller.Monitors.Count > 1)
            {
                _controller.MoveWidgetToVirtualPoint(id, vX - frame.ActualWidth * 0.5, vY - frame.ActualHeight * 0.5, snapToGrid: true, recordUndo: false);
            }
        };
        frame.DragCompleted += _ =>
        {
            _controller.ClearGuides();
            SyncHudControlsState();
        };
        frame.ResizeStarted += _ => _controller.RecordUndoCheckpoint();
        frame.ResizeDeltaRequested += (id, handle, dx, dy) =>
        {
            _controller.ResizeWidget(id, handle, dx, dy, snapToGrid: true, recordUndo: false);
        };
        frame.ToolbarActionRequested += (id, action) =>
        {
            switch (action)
            {
                case "lock": _controller.ToggleLock([id]); break;
                case "clickthrough": _controller.ToggleClickThrough([id]); break;
                case "duplicate":
                    _controller.SelectWidget(id, additive: false);
                    _controller.DuplicateSelected();
                    break;
                case "front": _controller.BringToFront([id]); break;
                case "back": _controller.SendToBack([id]); break;
                case "size-s": _controller.ResizeWidgetToPreset(id, "S"); break;
                case "size-m": _controller.ResizeWidgetToPreset(id, "M"); break;
                case "size-l": _controller.ResizeWidgetToPreset(id, "L"); break;
                case "compact":
                    _controller.UpdateWidgetCustomization(id, w => w.CompactMode = !w.CompactMode);
                    break;
                case "group": _controller.GroupSelected(); break;
                case "ungroup":
                    _controller.SelectWidget(id, additive: false);
                    _controller.UngroupSelected();
                    break;
                case "reset": ResetWidgetDefaults(id); break;
                case "customize":
                    PopulateInspector(id);
                    _inspectorDrawer.Visibility = Visibility.Visible;
                    break;
                case "delete":
                    _controller.SelectWidget(id, additive: false);
                    _controller.DeleteSelected();
                    break;
            }
            _refreshGalleryAction?.Invoke();
        };
        return frame;
    }

    private void SyncSelectionVisuals()
    {
        if (_disposed) return;
        foreach (var kv in _frames)
            kv.Value.SetSelected(_controller.SelectedWidgetIds.Contains(kv.Key));

        int selCount = _controller.SelectedWidgetIds.Count;
        var loc = LocalizationService.Instance;
        _hudStatusText.Text = $"{loc.Get("canvas.edit_mode")} · {_monitor.ShortDisplayName} · {loc.Get("canvas.grid_short")} {_controller.GridStepDip}px · {loc.Get("canvas.sel_short")} {selCount}";
    }

    private void RenderGuides(IReadOnlyList<AlignmentGuideLine> guides)
    {
        if (_disposed || !_controller.IsEditMode) return;
        ClearGuideLinesOnly();
        var accentColor = ThemeManager.Instance.CurrentPalette.PrimaryAccent;
        var stroke = new SolidColorBrush(Color.FromArgb(210, accentColor.R, accentColor.G, accentColor.B));
        foreach (var g in guides)
        {
            var line = new Line
            {
                Stroke = stroke,
                StrokeThickness = 1,
                StrokeDashArray = [4, 3],
                IsHitTestVisible = false,
                X1 = g.IsVertical ? g.PositionDip : g.StartDip,
                X2 = g.IsVertical ? g.PositionDip : g.EndDip,
                Y1 = g.IsVertical ? g.StartDip : g.PositionDip,
                Y2 = g.IsVertical ? g.EndDip : g.PositionDip
            };
            _guidesCanvas.Children.Add(line);
        }
    }

    private void ClearGuideLinesOnly()
    {
        for (int i = _guidesCanvas.Children.Count - 1; i >= 0; i--)
        {
            var child = _guidesCanvas.Children[i];
            if (!ReferenceEquals(child, _marqueeRect) && !ReferenceEquals(child, _dropPreviewBorder))
                _guidesCanvas.Children.RemoveAt(i);
        }
    }

    public Rect ComputeGalleryDropRect(string widgetTypeId, double cursorX, double cursorY, double sizeScale = 1.0)
    {
        _hub.WidgetRegistry.TryGet(widgetTypeId, out var desc);
        double clampedScale = Math.Clamp(sizeScale, 0.7, 1.6);
        double w = desc is not null
            ? Math.Clamp(Math.Round(desc.DefaultWidthDip * clampedScale), desc.MinWidthDip, _monitor.WorkDipWidth)
            : 260.0;
        double h = desc is not null
            ? Math.Clamp(Math.Round(desc.DefaultHeightDip * clampedScale), desc.MinHeightDip, _monitor.WorkDipHeight)
            : 150.0;

        double rawX = WidgetLayoutService.SnapToGrid(cursorX - w / 2.0, _controller.GridStepDip);
        double rawY = WidgetLayoutService.SnapToGrid(cursorY - h / 2.0, _controller.GridStepDip);
        double clampedX = Math.Clamp(rawX, 0, Math.Max(0, _monitor.WorkDipWidth - w));
        double clampedY = Math.Clamp(rawY, 0, Math.Max(0, _monitor.WorkDipHeight - h));
        return new Rect(clampedX, clampedY, w, h);
    }

    public WidgetInstanceConfig? CommitGalleryDrop(string widgetTypeId, double cursorX, double cursorY, double sizeScale = 1.0)
    {
        HideDropPreview();
        var rect = ComputeGalleryDropRect(widgetTypeId, cursorX, cursorY, sizeScale);
        var created = _controller.AddWidgetWithSize(widgetTypeId, _monitor.DeviceName, rect.X, rect.Y, sizeScale);
        SyncHudControlsState();
        return created;
    }

    public void ShowDropPreview(string widgetTypeId, double cursorX, double cursorY, double sizeScale = 1.0)
    {
        var rect = ComputeGalleryDropRect(widgetTypeId, cursorX, cursorY, sizeScale);
        _hub.WidgetRegistry.TryGet(widgetTypeId, out var desc);
        string title = desc is null
            ? widgetTypeId
            : (LocalizationService.Instance.IsTurkish ? desc.DisplayNameTr : desc.DisplayNameEn);
        Canvas.SetLeft(_dropPreviewBorder, rect.X);
        Canvas.SetTop(_dropPreviewBorder, rect.Y);
        _dropPreviewBorder.Width = rect.Width;
        _dropPreviewBorder.Height = rect.Height;
        _dropPreviewLabel.Text = $"{title}\n{rect.X:F0}, {rect.Y:F0} · {rect.Width:F0}×{rect.Height:F0}";
        _dropPreviewBorder.Visibility = Visibility.Visible;
    }

    public void HideDropPreview()
    {
        _dropPreviewBorder.Visibility = Visibility.Collapsed;
    }

    private static bool TryParseGalleryDragPayload(IDataObject data, out string typeId, out double sizeScale)
    {
        typeId = string.Empty;
        sizeScale = 1.0;
        if (!data.GetDataPresent(GalleryDragDataFormat)) return false;
        if (data.GetData(GalleryDragDataFormat) is not string payload || string.IsNullOrWhiteSpace(payload))
            return false;
        string[] parts = payload.Split('|');
        typeId = parts[0].Trim();
        if (parts.Length >= 2 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sc))
            sizeScale = Math.Clamp(sc, 0.7, 1.6);
        return !string.IsNullOrWhiteSpace(typeId);
    }

    private void OnCanvasDragOver(object sender, DragEventArgs e)
    {
        if (!_controller.IsEditMode || !TryParseGalleryDragPayload(e.Data, out string typeId, out double scale))
        {
            e.Effects = DragDropEffects.None;
            HideDropPreview();
            return;
        }
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        var pos = e.GetPosition(_guidesCanvas);
        ShowDropPreview(typeId, pos.X, pos.Y, scale);
    }

    private void OnCanvasDragLeave(object sender, DragEventArgs e)
    {
        var pos = e.GetPosition(_rootGrid);
        if (pos.X <= 1 || pos.Y <= 1 || pos.X >= _rootGrid.ActualWidth - 1 || pos.Y >= _rootGrid.ActualHeight - 1)
            HideDropPreview();
    }

    private void OnCanvasDrop(object sender, DragEventArgs e)
    {
        if (!_controller.IsEditMode || !TryParseGalleryDragPayload(e.Data, out string typeId, out double scale))
        {
            HideDropPreview();
            return;
        }
        e.Handled = true;
        var pos = e.GetPosition(_guidesCanvas);
        CommitGalleryDrop(typeId, pos.X, pos.Y, scale);
    }

    public Ik4rusPackageValidationResult ExportActiveLayoutToFile(string destinationPath) =>
        Ik4rusPackageService.ExportPackageFile(
            Ik4rusPackageKind.Layout,
            _hub.WidgetLayout.ActiveLayout.LayoutId,
            destinationPath,
            _hub);

    public Ik4rusPackageValidationResult ImportLayoutFromFile(string sourcePath)
    {
        var result = Ik4rusPackageService.ImportPackageFile(sourcePath, _hub);
        if (result.IsValid && !string.IsNullOrWhiteSpace(result.ImportedId))
        {
            _hub.WidgetLayout.SwitchLayout(result.ImportedId);
            RefreshLayoutSnapshotCombo();
            RebuildWidgets();
            SyncHudControlsState();
        }
        return result;
    }

    private void OnCanvasUpdated(DesktopLayoutDocument _)
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(SyncHudControlsState);
    }

    private void SyncHudControlsState()
    {
        var loc = LocalizationService.Instance;
        if (_hudGridBtn is not null)
        {
            string label = loc.Format("canvas.grid_btn", _controller.GridStepDip);
            _hudGridBtn.Content = label;
            AutomationProperties.SetName(_hudGridBtn, $"{label} - {loc.Get("canvas.grid_tip")}");
        }
        if (_hudUndoBtn is not null)
        {
            _hudUndoBtn.IsEnabled = _controller.CanUndo;
            _hudUndoBtn.Opacity = _controller.CanUndo ? 1.0 : 0.45;
        }
        if (_hudRedoBtn is not null)
        {
            _hudRedoBtn.IsEnabled = _controller.CanRedo;
            _hudRedoBtn.Opacity = _controller.CanRedo ? 1.0 : 0.45;
        }
        SyncSelectionVisuals();
    }

    private void OnLanguageChanged()
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(RefreshLocalizedChrome);
    }

    public void RefreshLocalizedChrome()
    {
        if (_disposed) return;
        var loc = LocalizationService.Instance;

        if (_hudAddWidgetBtn is not null)
        {
            _hudAddWidgetBtn.Content = loc.Get("canvas.add_widget");
            _hudAddWidgetBtn.ToolTip = loc.Get("canvas.add_widget_a11y");
            AutomationProperties.SetName(_hudAddWidgetBtn, loc.Get("canvas.add_widget_a11y"));
        }
        if (_hudGridBtn is not null)
            _hudGridBtn.ToolTip = loc.Get("canvas.grid_tip");
        if (_hudGroupBtn is not null)
        {
            _hudGroupBtn.Content = loc.Get("canvas.group");
            _hudGroupBtn.ToolTip = loc.Get("canvas.group_tip");
            AutomationProperties.SetName(_hudGroupBtn, loc.Get("canvas.group_tip"));
        }
        if (_hudDistHBtn is not null)
        {
            _hudDistHBtn.Content = loc.Get("canvas.dist_h");
            _hudDistHBtn.ToolTip = loc.Get("canvas.dist_h_tip");
            AutomationProperties.SetName(_hudDistHBtn, loc.Get("canvas.dist_h_tip"));
        }
        if (_hudDistVBtn is not null)
        {
            _hudDistVBtn.Content = loc.Get("canvas.dist_v");
            _hudDistVBtn.ToolTip = loc.Get("canvas.dist_v_tip");
            AutomationProperties.SetName(_hudDistVBtn, loc.Get("canvas.dist_v_tip"));
        }
        if (_hudUndoBtn is not null)
        {
            _hudUndoBtn.Content = loc.Get("canvas.undo");
            _hudUndoBtn.ToolTip = loc.Get("canvas.undo_tip");
            AutomationProperties.SetName(_hudUndoBtn, loc.Get("canvas.undo_tip"));
        }
        if (_hudRedoBtn is not null)
        {
            _hudRedoBtn.Content = loc.Get("canvas.redo");
            _hudRedoBtn.ToolTip = loc.Get("canvas.redo_tip");
            AutomationProperties.SetName(_hudRedoBtn, loc.Get("canvas.redo_tip"));
        }
        if (_hudLayoutCombo is not null)
        {
            _hudLayoutCombo.ToolTip = loc.Get("canvas.snapshots_tip");
            AutomationProperties.SetName(_hudLayoutCombo, loc.Get("canvas.snapshots_tip"));
        }
        if (_hudSnapBtn is not null)
        {
            _hudSnapBtn.Content = loc.Get("canvas.add_snap");
            _hudSnapBtn.ToolTip = loc.Get("canvas.add_snap_tip");
            AutomationProperties.SetName(_hudSnapBtn, loc.Get("canvas.add_snap_tip"));
        }
        if (_hudExportBtn is not null)
        {
            _hudExportBtn.Content = loc.Get("canvas.export");
            _hudExportBtn.ToolTip = loc.Get("canvas.export_title");
            AutomationProperties.SetName(_hudExportBtn, loc.Get("canvas.export_title"));
        }
        if (_hudImportBtn is not null)
        {
            _hudImportBtn.Content = loc.Get("canvas.import");
            _hudImportBtn.ToolTip = loc.Get("canvas.import_title");
            AutomationProperties.SetName(_hudImportBtn, loc.Get("canvas.import_title"));
        }
        if (_hudDoneBtn is not null)
        {
            _hudDoneBtn.Content = loc.Get("canvas.done");
            _hudDoneBtn.ToolTip = loc.Get("canvas.done_tip");
            AutomationProperties.SetName(_hudDoneBtn, loc.Get("canvas.done_tip"));
        }

        if (_galleryHeaderText is not null)
            _galleryHeaderText.Text = loc.Format("canvas.gallery_title", _hub.WidgetRegistry.GetAll().Count);
        if (_gallerySizeLabel is not null)
            _gallerySizeLabel.Text = loc.Get("canvas.size_label");
        if (_gallerySizeSBtn is not null)
        {
            _gallerySizeSBtn.ToolTip = loc.Get("canvas.size_s_tip");
            AutomationProperties.SetName(_gallerySizeSBtn, loc.Get("canvas.size_s_tip"));
        }
        if (_gallerySizeMBtn is not null)
        {
            _gallerySizeMBtn.ToolTip = loc.Get("canvas.size_m_tip");
            AutomationProperties.SetName(_gallerySizeMBtn, loc.Get("canvas.size_m_tip"));
        }
        if (_gallerySizeLBtn is not null)
        {
            _gallerySizeLBtn.ToolTip = loc.Get("canvas.size_l_tip");
            AutomationProperties.SetName(_gallerySizeLBtn, loc.Get("canvas.size_l_tip"));
        }
        if (_gallerySearchBox is not null)
        {
            _gallerySearchBox.Tag = loc.Get("canvas.gallery_search");
            AutomationProperties.SetName(_gallerySearchBox, loc.Get("canvas.gallery_search"));
        }

        _refreshGalleryAction?.Invoke();
        if (_inspectorDrawer.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(_activeInspectorWidgetId))
            PopulateInspector(_activeInspectorWidgetId);
        SyncHudControlsState();
    }

    private sealed record CanvasComboOption(string Key, string Value)
    {
        public override string ToString() => Value;
    }

    private void RefreshLayoutSnapshotCombo()
    {
        if (_hudLayoutCombo is null) return;
        _syncingLayoutCombo = true;
        try
        {
            var items = _hub.WidgetLayout.GetAllLayouts()
                .OrderByDescending(l => l.LayoutId.Equals("default", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(l => l.UpdatedUtc)
                .Select(l => new CanvasComboOption(l.LayoutId, l.Name))
                .ToList();
            _hudLayoutCombo.ItemsSource = items;
            _hudLayoutCombo.SelectedValue = _hub.WidgetLayout.ActiveLayout.LayoutId;
        }
        finally
        {
            _syncingLayoutCombo = false;
        }
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_controller.IsEditMode) return;
        if (e.OriginalSource != _rootGrid && e.OriginalSource != _widgetCanvas) return;

        _controller.ClearSelection();
        _isMarqueeSelecting = true;
        _marqueeOrigin = e.GetPosition(_guidesCanvas);
        Canvas.SetLeft(_marqueeRect, _marqueeOrigin.X);
        Canvas.SetTop(_marqueeRect, _marqueeOrigin.Y);
        _marqueeRect.Width = 0;
        _marqueeRect.Height = 0;
        _marqueeRect.Visibility = Visibility.Visible;
        _rootGrid.CaptureMouse();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isMarqueeSelecting) return;
        var cur = e.GetPosition(_guidesCanvas);
        double x = Math.Min(_marqueeOrigin.X, cur.X);
        double y = Math.Min(_marqueeOrigin.Y, cur.Y);
        Canvas.SetLeft(_marqueeRect, x);
        Canvas.SetTop(_marqueeRect, y);
        _marqueeRect.Width = Math.Abs(cur.X - _marqueeOrigin.X);
        _marqueeRect.Height = Math.Abs(cur.Y - _marqueeOrigin.Y);
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isMarqueeSelecting) return;
        _isMarqueeSelecting = false;
        _rootGrid.ReleaseMouseCapture();
        _marqueeRect.Visibility = Visibility.Collapsed;

        var cur = e.GetPosition(_guidesCanvas);
        if (Math.Abs(cur.X - _marqueeOrigin.X) > 4 || Math.Abs(cur.Y - _marqueeOrigin.Y) > 4)
        {
            _controller.SelectByMarquee(_monitor.DeviceName, _marqueeOrigin.X, _marqueeOrigin.Y,
                cur.X - _marqueeOrigin.X, cur.Y - _marqueeOrigin.Y);
        }
    }

    private void OnCanvasKeyDown(object sender, KeyEventArgs e)
    {
        if (!_controller.IsEditMode) return;

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.Escape)
        {
            ExitEditModeRequested?.Invoke();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            _controller.DeleteSelected();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.Z)
        {
            _controller.Undo();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.Y)
        {
            _controller.Redo();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.C)
        {
            _controller.CopySelected();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.V)
        {
            _controller.Paste();
            e.Handled = true;
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.canvas.duplicate", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            _controller.DuplicateSelected();
            e.Handled = true;
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.canvas.ungroup", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            _controller.UngroupSelected();
            e.Handled = true;
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.canvas.group", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            _controller.GroupSelected();
            e.Handled = true;
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.canvas.distribute_h", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            _controller.DistributeSelectedHorizontally();
            e.Handled = true;
        }
        else if (IK4RUS.Desktop.Core.Hotkeys.LocalShortcutRuntime.Matches("local.canvas.distribute_v", e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            _controller.DistributeSelectedVertically();
            e.Handled = true;
        }
    }

    private Border BuildEditHudBar()
    {
        var loc = LocalizationService.Instance;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        panel.Children.Add(_hudStatusText);

        Button MakeHudBtn(string text, string? a11yName, Action onClick)
        {
            var b = WidgetUiFactory.MakeMiniButton(text, a11yName, 11);
            b.Height = 26;
            b.Padding = new Thickness(10, 0, 10, 0);
            b.Margin = new Thickness(3, 0, 3, 0);
            AutomationProperties.SetName(b, a11yName ?? text);
            b.Click += (_, _) => onClick();
            return b;
        }

        _hudAddWidgetBtn = MakeHudBtn(loc.Get("canvas.add_widget"), loc.Get("canvas.add_widget_a11y"), () =>
            _libraryDrawer.Visibility = _libraryDrawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        panel.Children.Add(_hudAddWidgetBtn);

        _hudGridBtn = MakeHudBtn(loc.Format("canvas.grid_btn", _controller.GridStepDip), loc.Get("canvas.grid_tip"), () =>
        {
            int next = _controller.GridStepDip switch { 4 => 8, 8 => 16, 16 => 24, _ => 4 };
            _controller.SetGridStep(next);
            SyncHudControlsState();
        });
        panel.Children.Add(_hudGridBtn);

        _hudGroupBtn = MakeHudBtn(loc.Get("canvas.group"), loc.Get("canvas.group_tip"), () => _controller.GroupSelected());
        panel.Children.Add(_hudGroupBtn);
        _hudDistHBtn = MakeHudBtn(loc.Get("canvas.dist_h"), loc.Get("canvas.dist_h_tip"), () => _controller.DistributeSelectedHorizontally());
        panel.Children.Add(_hudDistHBtn);
        _hudDistVBtn = MakeHudBtn(loc.Get("canvas.dist_v"), loc.Get("canvas.dist_v_tip"), () => _controller.DistributeSelectedVertically());
        panel.Children.Add(_hudDistVBtn);

        _hudUndoBtn = MakeHudBtn(loc.Get("canvas.undo"), loc.Get("canvas.undo_tip"), () => { _controller.Undo(); SyncHudControlsState(); });
        panel.Children.Add(_hudUndoBtn);

        _hudRedoBtn = MakeHudBtn(loc.Get("canvas.redo"), loc.Get("canvas.redo_tip"), () => { _controller.Redo(); SyncHudControlsState(); });
        panel.Children.Add(_hudRedoBtn);

        _hudLayoutCombo = new ComboBox
        {
            Width = 118,
            Height = 26,
            Margin = new Thickness(4, 0, 2, 0),
            FontSize = 10.5,
            DisplayMemberPath = "Value",
            SelectedValuePath = "Key",
            ToolTip = loc.Get("canvas.snapshots_tip")
        };
        AutomationProperties.SetName(_hudLayoutCombo, loc.Get("canvas.snapshots_tip"));
        _hudLayoutCombo.SelectionChanged += (_, _) =>
        {
            if (_syncingLayoutCombo) return;
            if (_hudLayoutCombo.SelectedItem is CanvasComboOption kv &&
                !kv.Key.Equals(_hub.WidgetLayout.ActiveLayout.LayoutId, StringComparison.OrdinalIgnoreCase))
            {
                _hub.WidgetLayout.SwitchLayout(kv.Key);
                RebuildWidgets();
                SyncHudControlsState();
            }
        };
        panel.Children.Add(_hudLayoutCombo);
        RefreshLayoutSnapshotCombo();

        _hudSnapBtn = MakeHudBtn(loc.Get("canvas.add_snap"), loc.Get("canvas.add_snap_tip"), () =>
        {
            var snap = _hub.WidgetLayout.CreateLayoutSnapshot();
            _hub.WidgetLayout.SwitchLayout(snap.LayoutId);
            RefreshLayoutSnapshotCombo();
            _hub.Notifications.Publish(LocalizationService.Instance.Format("canvas.snap_saved", snap.Name), Shell.DynamicCore.CoreNotificationKind.General);
        });
        panel.Children.Add(_hudSnapBtn);

        _hudExportBtn = MakeHudBtn(loc.Get("canvas.export"), loc.Get("canvas.export_title"), () =>
        {
            var dlg = new SaveFileDialog
            {
                Title = LocalizationService.Instance.Get("canvas.export_title"),
                Filter = "IK4RUS Layout (*.iklayout)|*.iklayout",
                FileName = $"{_hub.WidgetLayout.ActiveLayout.LayoutId}.iklayout"
            };
            if (dlg.ShowDialog() == true)
            {
                var res = ExportActiveLayoutToFile(dlg.FileName);
                _hub.Notifications.Publish(res.Message, Shell.DynamicCore.CoreNotificationKind.General);
            }
        });
        panel.Children.Add(_hudExportBtn);

        _hudImportBtn = MakeHudBtn(loc.Get("canvas.import"), loc.Get("canvas.import_title"), () =>
        {
            var dlg = new OpenFileDialog
            {
                Title = LocalizationService.Instance.Get("canvas.import_title"),
                Filter = "IK4RUS Layout (*.iklayout)|*.iklayout"
            };
            if (dlg.ShowDialog() == true)
            {
                var res = ImportLayoutFromFile(dlg.FileName);
                _hub.Notifications.Publish(res.Message, Shell.DynamicCore.CoreNotificationKind.General);
            }
        });
        panel.Children.Add(_hudImportBtn);

        _hudDoneBtn = MakeHudBtn(loc.Get("canvas.done"), loc.Get("canvas.done_tip"), () => ExitEditModeRequested?.Invoke());
        panel.Children.Add(_hudDoneBtn);

        var hud = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 6, 8, 6),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 18, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = panel
        };
        hud.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        hud.SetResourceReference(Border.BorderBrushProperty, "PrimaryAccentBrush");
        return hud;
    }

    private Border BuildWidgetLibraryDrawer()
    {
        var loc = LocalizationService.Instance;
        var outer = new StackPanel();
        KeyboardNavigation.SetTabNavigation(outer, KeyboardNavigationMode.Cycle);
        _galleryHeaderText = new TextBlock
        {
            Text = loc.Format("canvas.gallery_title", _hub.WidgetRegistry.GetAll().Count),
            FontFamily = WidgetUiFactory.MonoFont,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        _galleryHeaderText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        outer.Children.Add(_galleryHeaderText);

        // Studio mode tabs: Gallery (catalog with miniature previews) vs Active Widgets (mounted instances manager)
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        _galleryTabCatalogBtn = WidgetUiFactory.MakeMiniButton(LocalizationService.Instance.IsTurkish ? "Galeri" : "Gallery", null, 10);
        _galleryTabActiveBtn = WidgetUiFactory.MakeMiniButton(LocalizationService.Instance.IsTurkish ? "Aktif" : "Active", null, 10);
        void SyncGalleryTabButtons()
        {
            var tb = WidgetThemeBrushes.Current();
            bool trTab = LocalizationService.Instance.IsTurkish;
            int activeTotal = _hub.WidgetLayout.ActiveLayout.Widgets.Count;
            _galleryTabCatalogBtn.Content = trTab ? "Galeri" : "Gallery";
            _galleryTabActiveBtn.Content = trTab ? $"Aktif ({activeTotal})" : $"Active ({activeTotal})";
            WidgetUiFactory.StyleButton(_galleryTabCatalogBtn, tb, isActive: !_galleryShowingActiveTab);
            WidgetUiFactory.StyleButton(_galleryTabActiveBtn, tb, isActive: _galleryShowingActiveTab);
        }
        _galleryTabCatalogBtn.Click += (_, _) => { _galleryShowingActiveTab = false; SyncGalleryTabButtons(); _refreshGalleryAction?.Invoke(); };
        _galleryTabActiveBtn.Click += (_, _) => { _galleryShowingActiveTab = true; SyncGalleryTabButtons(); _refreshGalleryAction?.Invoke(); };
        tabRow.Children.Add(_galleryTabCatalogBtn);
        tabRow.Children.Add(_galleryTabActiveBtn);
        outer.Children.Add(tabRow);
        SyncGalleryTabButtons();

        // Size preset selector (S = 0.85x, M = 1.0x, L = 1.25x)
        double selectedSizeScale = 1.0;
        var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        _gallerySizeLabel = new TextBlock { Text = loc.Get("canvas.size_label"), FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        _gallerySizeLabel.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        sizeRow.Children.Add(_gallerySizeLabel);
        _gallerySizeSBtn = WidgetUiFactory.MakeMiniButton("S", loc.Get("canvas.size_s_tip"), 10);
        _gallerySizeMBtn = WidgetUiFactory.MakeMiniButton("M", loc.Get("canvas.size_m_tip"), 10);
        _gallerySizeLBtn = WidgetUiFactory.MakeMiniButton("L", loc.Get("canvas.size_l_tip"), 10);
        AutomationProperties.SetName(_gallerySizeSBtn, loc.Get("canvas.size_s_tip"));
        AutomationProperties.SetName(_gallerySizeMBtn, loc.Get("canvas.size_m_tip"));
        AutomationProperties.SetName(_gallerySizeLBtn, loc.Get("canvas.size_l_tip"));
        void SyncSizeButtons()
        {
            var tb = WidgetThemeBrushes.Current();
            WidgetUiFactory.StyleButton(_gallerySizeSBtn, tb, isActive: selectedSizeScale < 0.95);
            WidgetUiFactory.StyleButton(_gallerySizeMBtn, tb, isActive: selectedSizeScale is >= 0.95 and <= 1.1);
            WidgetUiFactory.StyleButton(_gallerySizeLBtn, tb, isActive: selectedSizeScale > 1.1);
        }
        _gallerySizeSBtn.Click += (_, _) => { selectedSizeScale = 0.85; SyncSizeButtons(); };
        _gallerySizeMBtn.Click += (_, _) => { selectedSizeScale = 1.0; SyncSizeButtons(); };
        _gallerySizeLBtn.Click += (_, _) => { selectedSizeScale = 1.25; SyncSizeButtons(); };
        sizeRow.Children.Add(_gallerySizeSBtn);
        sizeRow.Children.Add(_gallerySizeMBtn);
        sizeRow.Children.Add(_gallerySizeLBtn);
        outer.Children.Add(sizeRow);
        SyncSizeButtons();

        // Live search filter box
        _gallerySearchBox = WidgetUiFactory.MakeInputBox(loc.Get("canvas.gallery_search"), 11);
        _gallerySearchBox.Margin = new Thickness(0, 0, 0, 5);
        AutomationProperties.SetName(_gallerySearchBox, loc.Get("canvas.gallery_search"));
        outer.Children.Add(_gallerySearchBox);

        // Category filter chips (All / ★ Fav / Time / Productivity / Media / System / Navigation / Personal / Info)
        var catWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        string[] categories = ["All", "Favorites", "Time", "Productivity", "Media", "System", "Navigation", "Personal", "Information"];
        var catButtons = new List<(string Cat, Button Btn)>();
        void SyncCatButtons()
        {
            var tb = WidgetThemeBrushes.Current();
            bool tr = LocalizationService.Instance.IsTurkish;
            foreach (var (c, b) in catButtons)
            {
                b.Content = c switch
                {
                    "All" => tr ? "Tümü" : "All",
                    "Favorites" => "★",
                    "Time" => tr ? "Zaman" : "Time",
                    "Productivity" => tr ? "Üretken" : "Work",
                    "Media" => tr ? "Medya" : "Media",
                    "System" => tr ? "Sistem" : "Sys",
                    "Navigation" => tr ? "Gezinti" : "Nav",
                    "Personal" => tr ? "Kişisel" : "Pers",
                    "Information" => tr ? "Bilgi" : "Info",
                    _ => c
                };
                WidgetUiFactory.StyleButton(b, tb, isActive: string.Equals(_galleryCategoryFilter, c, StringComparison.OrdinalIgnoreCase));
            }
        }
        foreach (string cat in categories)
        {
            string c = cat;
            var cb = WidgetUiFactory.MakeMiniButton(c, c, 9.5);
            cb.Padding = new Thickness(5, 2, 5, 2);
            cb.Margin = new Thickness(0, 0, 3, 3);
            cb.Click += (_, _) =>
            {
                _galleryCategoryFilter = c;
                SyncCatButtons();
                _refreshGalleryAction?.Invoke();
            };
            catButtons.Add((c, cb));
            catWrap.Children.Add(cb);
        }
        outer.Children.Add(catWrap);
        SyncCatButtons();

        var list = new StackPanel();
        void PopulateGallery(string filter)
        {
            list.Children.Clear();
            SyncCatButtons();
            SyncGalleryTabButtons();
            var curLoc = LocalizationService.Instance;
            bool tr = curLoc.IsTurkish;
            var tb = WidgetThemeBrushes.Current();

            if (_galleryShowingActiveTab)
            {
                var mounted = _hub.WidgetLayout.ActiveLayout.Widgets.OrderBy(w => w.ZIndex).ToList();
                if (mounted.Count == 0)
                {
                    list.Children.Add(new TextBlock
                    {
                        Text = tr ? "Henüz masaüstüne eklenmiş widget yok." : "No widgets placed on desktop yet.",
                        FontSize = 11,
                        Foreground = tb.MutedText,
                        Margin = new Thickness(4, 8, 4, 8),
                        TextWrapping = TextWrapping.Wrap
                    });
                    return;
                }
                foreach (var inst in mounted)
                {
                    _hub.WidgetRegistry.TryGet(inst.WidgetTypeId, out var wDesc);
                    string wName = !string.IsNullOrWhiteSpace(inst.CustomTitle)
                        ? inst.CustomTitle
                        : (wDesc is not null ? (tr ? wDesc.DisplayNameTr : wDesc.DisplayNameEn) : inst.WidgetTypeId);
                    string instId = inst.InstanceId;

                    var card = new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Background = tb.ElevatedSurface,
                        BorderBrush = tb.Border,
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(7, 5, 7, 5),
                        Margin = new Thickness(0, 2, 0, 3)
                    };
                    var row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var metaStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    metaStack.Children.Add(new TextBlock { Text = wName, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = inst.IsVisible ? tb.PrimaryText : tb.MutedText, TextTrimming = TextTrimming.CharacterEllipsis });
                    metaStack.Children.Add(new TextBlock { Text = $"{inst.MonitorSlot} · {inst.Width:F0}×{inst.Height:F0}", FontFamily = WidgetUiFactory.MonoFont, FontSize = 9, Foreground = tb.SecondaryText });
                    Grid.SetColumn(metaStack, 0);

                    var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var visBtn = WidgetUiFactory.MakeMiniButton(inst.IsVisible ? "👁" : "⊘", tr ? "Göster / Gizle" : "Show / Hide", 9.5);
                    WidgetUiFactory.StyleButton(visBtn, tb, isActive: inst.IsVisible);
                    visBtn.Click += (_, _) =>
                    {
                        _controller.UpdateWidgetCustomization(instId, w => w.IsVisible = !w.IsVisible);
                        PopulateGallery(_gallerySearchBox.Text);
                    };
                    var inspBtn = WidgetUiFactory.MakeMiniButton("*", tr ? "Özelleştir" : "Customize", 9.5);
                    WidgetUiFactory.StyleButton(inspBtn, tb);
                    inspBtn.Click += (_, _) =>
                    {
                        _controller.SelectWidget(instId, additive: false);
                        PopulateInspector(instId);
                        _inspectorDrawer.Visibility = Visibility.Visible;
                    };
                    var rstBtn = WidgetUiFactory.MakeMiniButton("↺", tr ? "Sıfırla" : "Reset", 9.5);
                    WidgetUiFactory.StyleButton(rstBtn, tb);
                    rstBtn.Click += (_, _) => { ResetWidgetDefaults(instId); PopulateGallery(_gallerySearchBox.Text); };
                    var delBtn = WidgetUiFactory.MakeMiniButton("×", tr ? "Kaldır" : "Remove", 9.5);
                    WidgetUiFactory.StyleButton(delBtn, tb, isDanger: true);
                    delBtn.Click += (_, _) =>
                    {
                        _controller.SelectWidget(instId, additive: false);
                        _controller.DeleteSelected();
                        PopulateGallery(_gallerySearchBox.Text);
                    };
                    btns.Children.Add(visBtn);
                    btns.Children.Add(inspBtn);
                    btns.Children.Add(rstBtn);
                    btns.Children.Add(delBtn);
                    Grid.SetColumn(btns, 1);

                    row.Children.Add(metaStack);
                    row.Children.Add(btns);
                    card.Child = row;
                    list.Children.Add(card);
                }
                return;
            }

            string q = LocalizationService.FoldTurkish(filter.Trim());
            var favSet = (_hub.SettingsStore.Current.FavoriteWidgetTypeIds ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var activeCounts = _hub.WidgetLayout.ActiveLayout.Widgets
                .GroupBy(w => w.WidgetTypeId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var ordered = _hub.WidgetRegistry.GetAll()
                .OrderByDescending(d => favSet.Contains(d.TypeId))
                .ThenBy(d => d.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(d => tr ? d.DisplayNameTr : d.DisplayNameEn, StringComparer.OrdinalIgnoreCase);

            foreach (var desc in ordered)
            {
                bool isFav = favSet.Contains(desc.TypeId);
                if (string.Equals(_galleryCategoryFilter, "Favorites", StringComparison.OrdinalIgnoreCase) && !isFav)
                    continue;
                if (!string.Equals(_galleryCategoryFilter, "All", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(_galleryCategoryFilter, "Favorites", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(desc.Category, _galleryCategoryFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(q))
                {
                    string hay = LocalizationService.FoldTurkish($"{desc.DisplayNameTr} {desc.DisplayNameEn} {desc.Category} {desc.TypeId}");
                    if (!hay.Contains(q, StringComparison.Ordinal)) continue;
                }

                string displayName = tr ? desc.DisplayNameTr : desc.DisplayNameEn;
                int count = activeCounts.GetValueOrDefault(desc.TypeId, 0);
                string countSuffix = count > 0 ? $"  [×{count}]" : string.Empty;
                string tip = curLoc.Format("canvas.gallery_item_tip", displayName);

                var row = new Grid { Margin = new Thickness(0, 2, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // Miniature visual preview card inside gallery button (icon badge + mini skeleton preview + title/category)
                var cardContent = new Grid();
                cardContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cardContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var miniThumb = new Border
                {
                    Width = 34,
                    Height = 28,
                    CornerRadius = new CornerRadius(6),
                    Background = tb.Surface,
                    BorderBrush = tb.Border,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 8, 0),
                    Padding = new Thickness(3)
                };
                var thumbStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                thumbStack.Children.Add(WidgetUiFactory.MakeVectorIcon(desc.IconKey, 12, tb.Accent));
                thumbStack.Children.Add(new Border { Width = 20, Height = 2, CornerRadius = new CornerRadius(1), Background = tb.Accent, Opacity = 0.55, Margin = new Thickness(0, 3, 0, 0) });
                miniThumb.Child = thumbStack;
                Grid.SetColumn(miniThumb, 0);

                var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                textCol.Children.Add(new TextBlock { Text = $"{displayName}{countSuffix}", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = tb.PrimaryText, TextTrimming = TextTrimming.CharacterEllipsis });
                textCol.Children.Add(new TextBlock { Text = $"{desc.Category} · {desc.DefaultWidthDip:F0}×{desc.DefaultHeightDip:F0}", FontFamily = WidgetUiFactory.MonoFont, FontSize = 9, Foreground = tb.SecondaryText });
                Grid.SetColumn(textCol, 1);

                cardContent.Children.Add(miniThumb);
                cardContent.Children.Add(textCol);

                var btn = WidgetUiFactory.MakeMiniButton(string.Empty, tip, 11);
                btn.Content = cardContent;
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                btn.Padding = new Thickness(6, 5, 6, 5);
                btn.Margin = new Thickness(0, 0, 3, 0);
                AutomationProperties.SetName(btn, tip);
                string typeId = desc.TypeId;
                Point? dragOrigin = null;
                btn.PreviewMouseLeftButtonDown += (_, pe) => dragOrigin = pe.GetPosition(btn);
                btn.PreviewMouseMove += (_, pe) =>
                {
                    if (pe.LeftButton != MouseButtonState.Pressed || dragOrigin is null) return;
                    var cur = pe.GetPosition(btn);
                    if (Math.Abs(cur.X - dragOrigin.Value.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                        Math.Abs(cur.Y - dragOrigin.Value.Y) >= SystemParameters.MinimumVerticalDragDistance)
                    {
                        dragOrigin = null;
                        string payload = $"{typeId}|{selectedSizeScale.ToString("F2", CultureInfo.InvariantCulture)}";
                        try
                        {
                            DragDrop.DoDragDrop(btn, new DataObject(GalleryDragDataFormat, payload), DragDropEffects.Copy);
                        }
                        finally
                        {
                            HideDropPreview();
                        }
                    }
                };
                btn.Click += (_, _) =>
                {
                    _controller.AddWidgetWithSize(typeId, _monitor.DeviceName, x: null, y: null, sizeScale: selectedSizeScale);
                    SyncHudControlsState();
                    PopulateGallery(_gallerySearchBox.Text);
                };
                Grid.SetColumn(btn, 0);

                var favBtn = WidgetUiFactory.MakeMiniButton(isFav ? "★" : "☆", tr ? "Favori widget" : "Favorite widget", 10.5);
                favBtn.Padding = new Thickness(5, 4, 5, 4);
                WidgetUiFactory.StyleButton(favBtn, tb, isActive: isFav);
                favBtn.Click += (_, _) =>
                {
                    ToggleFavoriteWidgetType(typeId);
                    PopulateGallery(_gallerySearchBox.Text);
                };
                Grid.SetColumn(favBtn, 1);

                row.Children.Add(btn);
                row.Children.Add(favBtn);
                list.Children.Add(row);
            }
        }

        _refreshGalleryAction = () => PopulateGallery(_gallerySearchBox.Text);
        _gallerySearchBox.TextChanged += (_, _) => PopulateGallery(_gallerySearchBox.Text);
        PopulateGallery(string.Empty);

        outer.Children.Add(new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });

        var drawer = new Border
        {
            Width = 258,
            MaxHeight = 520,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(20, 68, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = outer
        };
        drawer.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        drawer.SetResourceReference(Border.BorderBrushProperty, "BorderBrushToken");
        return drawer;
    }

    private Border BuildInspectorDrawer(StackPanel content)
    {
        KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.Cycle);
        var drawer = new Border
        {
            Width = 260,
            MaxHeight = 520,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 68, 20, 0),
            Visibility = Visibility.Collapsed,
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content }
        };
        drawer.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        drawer.SetResourceReference(Border.BorderBrushProperty, "BorderBrushToken");
        return drawer;
    }

    private void PopulateInspector(string instanceId)
    {
        _activeInspectorWidgetId = instanceId;
        _inspectorContent.Children.Clear();
        var cfg = _hub.WidgetLayout.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (cfg is null) return;

        var loc = LocalizationService.Instance;
        bool tr = loc.IsTurkish;
        _hub.WidgetRegistry.TryGet(cfg.WidgetTypeId, out var desc);
        string typeLabel = desc is not null
            ? (tr ? desc.DisplayNameTr : desc.DisplayNameEn)
            : cfg.WidgetTypeId.ToUpperInvariant();

        var title = new TextBlock
        {
            Text = loc.Format("canvas.inspector_title", typeLabel.ToUpper(loc.Culture)),
            FontFamily = WidgetUiFactory.MonoFont,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryAccentBrush");
        _inspectorContent.Children.Add(title);

        CheckBox MakeCheck(string label, bool isChecked, Action<bool> onChanged)
        {
            var cb = new CheckBox { Content = label, IsChecked = isChecked, Margin = new Thickness(0, 4, 0, 4) };
            cb.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
            AutomationProperties.SetName(cb, label);
            cb.Checked += (_, _) => onChanged(true);
            cb.Unchecked += (_, _) => onChanged(false);
            return cb;
        }

        _inspectorContent.Children.Add(MakeCheck(loc.Get("canvas.insp_borderless"), cfg.BorderlessTransparent, v => _controller.UpdateWidgetCustomization(instanceId, w => w.BorderlessTransparent = v)));
        _inspectorContent.Children.Add(MakeCheck(tr ? "Kompakt Mod" : "Compact Mode", cfg.CompactMode, v => _controller.UpdateWidgetCustomization(instanceId, w => w.CompactMode = v)));
        _inspectorContent.Children.Add(MakeCheck(tr ? "Özel Başlığı Göster" : "Show Custom Title", cfg.ShowTitle, v => _controller.UpdateWidgetCustomization(instanceId, w => w.ShowTitle = v)));
        _inspectorContent.Children.Add(MakeCheck(loc.Get("canvas.insp_lock"), cfg.IsLocked, v => _controller.UpdateWidgetCustomization(instanceId, w => w.IsLocked = v)));
        _inspectorContent.Children.Add(MakeCheck(loc.Get("canvas.insp_clickthrough"), cfg.ClickThrough, v => _controller.UpdateWidgetCustomization(instanceId, w => w.ClickThrough = v)));

        TextBlock MakeLbl(string text)
        {
            var tb = new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 8, 0, 2) };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
            return tb;
        }

        // Quick S / M / L size preset buttons inside Inspector
        _inspectorContent.Children.Add(MakeLbl(tr ? "Hızlı Boyut (S / M / L)" : "Quick Size (S / M / L)"));
        var sizePresetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
        foreach (string sz in new[] { "S", "M", "L" })
        {
            string sCode = sz;
            var sBtn = WidgetUiFactory.MakeMiniButton(sCode, null, 10.5);
            sBtn.Padding = new Thickness(12, 3, 12, 3);
            sBtn.Margin = new Thickness(0, 0, 5, 0);
            sBtn.Click += (_, _) => _controller.ResizeWidgetToPreset(instanceId, sCode);
            sizePresetRow.Children.Add(sBtn);
        }
        _inspectorContent.Children.Add(sizePresetRow);

        // Optional Custom Title box
        string customTitleLbl = tr ? "Özel Başlık" : "Custom Title";
        _inspectorContent.Children.Add(MakeLbl(customTitleLbl));
        var customTitleBox = new TextBox { Text = cfg.CustomTitle ?? string.Empty, Margin = new Thickness(0, 2, 0, 4) };
        AutomationProperties.SetName(customTitleBox, customTitleLbl);
        customTitleBox.LostFocus += (_, _) => _controller.UpdateWidgetCustomization(instanceId, w => w.CustomTitle = string.IsNullOrWhiteSpace(customTitleBox.Text) ? null : customTitleBox.Text.Trim());
        customTitleBox.KeyDown += (_, ke) => { if (ke.Key == Key.Enter) _controller.UpdateWidgetCustomization(instanceId, w => w.CustomTitle = string.IsNullOrWhiteSpace(customTitleBox.Text) ? null : customTitleBox.Text.Trim()); };
        _inspectorContent.Children.Add(customTitleBox);

        string opLabel = loc.Get("canvas.insp_opacity");
        _inspectorContent.Children.Add(MakeLbl(opLabel));
        var opSlider = new Slider { Minimum = 0.2, Maximum = 1.0, Value = cfg.Opacity };
        AutomationProperties.SetName(opSlider, opLabel);
        opSlider.ValueChanged += (_, e) => _controller.UpdateWidgetCustomization(instanceId, w => w.Opacity = e.NewValue);
        _inspectorContent.Children.Add(opSlider);

        string scLabel = loc.Get("canvas.insp_scale");
        _inspectorContent.Children.Add(MakeLbl(scLabel));
        var scSlider = new Slider { Minimum = 0.6, Maximum = 1.8, Value = cfg.Scale };
        AutomationProperties.SetName(scSlider, scLabel);
        scSlider.ValueChanged += (_, e) => _controller.UpdateWidgetCustomization(instanceId, w => w.Scale = e.NewValue);
        _inspectorContent.Children.Add(scSlider);

        string crLabel = loc.Get("canvas.insp_radius");
        _inspectorContent.Children.Add(MakeLbl(crLabel));
        var crSlider = new Slider { Minimum = 0, Maximum = 28, Value = cfg.CornerRadius };
        AutomationProperties.SetName(crSlider, crLabel);
        crSlider.ValueChanged += (_, e) => _controller.UpdateWidgetCustomization(instanceId, w => w.CornerRadius = e.NewValue);
        _inspectorContent.Children.Add(crSlider);

        string borderLbl = tr ? "Kenarlık Kalınlığı" : "Border Thickness";
        _inspectorContent.Children.Add(MakeLbl(borderLbl));
        var borderSlider = new Slider { Minimum = 0, Maximum = 3, TickFrequency = 0.5, IsSnapToTickEnabled = true, Value = cfg.BorderThickness };
        AutomationProperties.SetName(borderSlider, borderLbl);
        borderSlider.ValueChanged += (_, e) => _controller.UpdateWidgetCustomization(instanceId, w => w.BorderThickness = e.NewValue);
        _inspectorContent.Children.Add(borderSlider);

        string fontLbl = tr ? "Yazı Tipi" : "Font Family";
        _inspectorContent.Children.Add(MakeLbl(fontLbl));
        var fontCombo = new ComboBox
        {
            ItemsSource = new[] { "Inter", "Segoe UI Variable", "Segoe UI", "JetBrains Mono", "Consolas" },
            SelectedItem = string.IsNullOrWhiteSpace(cfg.FontFamily) ? "Inter" : cfg.FontFamily,
            Margin = new Thickness(0, 2, 0, 4)
        };
        if (fontCombo.SelectedIndex < 0) fontCombo.SelectedIndex = 0;
        AutomationProperties.SetName(fontCombo, fontLbl);
        fontCombo.SelectionChanged += (_, _) =>
        {
            if (fontCombo.SelectedItem is string f && !string.IsNullOrWhiteSpace(f))
                _controller.UpdateWidgetCustomization(instanceId, w => w.FontFamily = f);
        };
        _inspectorContent.Children.Add(fontCombo);

        string fontScaleLbl = tr ? "Yazı Boyutu Ölçeği" : "Font Size Scale";
        _inspectorContent.Children.Add(MakeLbl(fontScaleLbl));
        var fontScaleSlider = new Slider { Minimum = 0.75, Maximum = 1.4, Value = Math.Clamp(cfg.FontSizeScale, 0.75, 1.4) };
        AutomationProperties.SetName(fontScaleSlider, fontScaleLbl);
        fontScaleSlider.ValueChanged += (_, e) => _controller.UpdateWidgetCustomization(instanceId, w => w.FontSizeScale = e.NewValue);
        _inspectorContent.Children.Add(fontScaleSlider);

        string themeLabel = loc.Get("canvas.insp_theme");
        _inspectorContent.Children.Add(MakeLbl(themeLabel));
        var themeItems = new List<CanvasComboOption> { new(string.Empty, loc.Get("canvas.insp_theme_default")) };
        foreach (var t in ThemeManager.Instance.Repository.GetAllThemes())
            themeItems.Add(new CanvasComboOption(t.Id, t.GetDisplayName(tr)));
        var themeCombo = new ComboBox
        {
            ItemsSource = themeItems,
            DisplayMemberPath = "Value",
            SelectedValuePath = "Key",
            SelectedValue = cfg.ThemeOverrideId ?? string.Empty,
            Margin = new Thickness(0, 2, 0, 4)
        };
        AutomationProperties.SetName(themeCombo, themeLabel);
        themeCombo.SelectionChanged += (_, _) =>
        {
            if (themeCombo.SelectedItem is CanvasComboOption kv)
                _controller.UpdateWidgetCustomization(instanceId, w => w.ThemeOverrideId = string.IsNullOrWhiteSpace(kv.Key) ? null : kv.Key);
        };
        _inspectorContent.Children.Add(themeCombo);

        // Per-instance Sticky Notes selector (CustomSettings["noteId"])
        if (cfg.WidgetTypeId.Equals("sticky-notes", StringComparison.OrdinalIgnoreCase))
        {
            string noteLabel = loc.Get("canvas.insp_note");
            _inspectorContent.Children.Add(MakeLbl(noteLabel));
            var noteItems = new List<CanvasComboOption> { new(string.Empty, loc.Get("canvas.insp_note_auto")) };
            foreach (var n in _hub.StickyNotes.GetAllNotes())
                noteItems.Add(new CanvasComboOption(n.Id, string.IsNullOrWhiteSpace(n.Title) ? n.Id : n.Title));
            var noteCombo = new ComboBox
            {
                ItemsSource = noteItems,
                DisplayMemberPath = "Value",
                SelectedValuePath = "Key",
                SelectedValue = cfg.CustomSettings.GetValueOrDefault("noteId") ?? string.Empty,
                Margin = new Thickness(0, 2, 0, 4)
            };
            AutomationProperties.SetName(noteCombo, noteLabel);
            noteCombo.SelectionChanged += (_, _) =>
            {
                if (noteCombo.SelectedItem is CanvasComboOption kv)
                {
                    _controller.UpdateWidgetCustomization(instanceId, w =>
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key)) w.CustomSettings.Remove("noteId");
                        else w.CustomSettings["noteId"] = kv.Key;
                    });
                }
            };
            _inspectorContent.Children.Add(noteCombo);
        }

        // Per-instance Clock timezone selector (CustomSettings["timezone"])
        if (cfg.WidgetTypeId.Equals("clock", StringComparison.OrdinalIgnoreCase))
        {
            string tzLabel = loc.Get("canvas.insp_timezone");
            _inspectorContent.Children.Add(MakeLbl(tzLabel));
            var tzItems = new List<CanvasComboOption> { new(string.Empty, loc.Get("canvas.insp_timezone_local")) };
            foreach (var tz in Core.Widgets.ClockWidgetEngine.GetAvailableTimeZones())
                tzItems.Add(new CanvasComboOption(tz.Id, tz.DisplayName));
            var tzCombo = new ComboBox
            {
                ItemsSource = tzItems,
                DisplayMemberPath = "Value",
                SelectedValuePath = "Key",
                SelectedValue = cfg.CustomSettings.GetValueOrDefault("timezone") ?? string.Empty,
                Margin = new Thickness(0, 2, 0, 4)
            };
            AutomationProperties.SetName(tzCombo, tzLabel);
            tzCombo.SelectionChanged += (_, _) =>
            {
                if (tzCombo.SelectedItem is CanvasComboOption kv)
                {
                    _controller.UpdateWidgetCustomization(instanceId, w =>
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key)) w.CustomSettings.Remove("timezone");
                        else w.CustomSettings["timezone"] = kv.Key;
                    });
                }
            };
            _inspectorContent.Children.Add(tzCombo);
        }

        string resetLabel = tr ? "Varsayılana Sıfırla" : "Reset to Defaults";
        var resetBtn = WidgetUiFactory.MakeMiniButton(resetLabel, null, 10.5);
        resetBtn.Margin = new Thickness(0, 10, 0, 0);
        resetBtn.Padding = new Thickness(8, 4, 8, 4);
        AutomationProperties.SetName(resetBtn, resetLabel);
        resetBtn.Click += (_, _) =>
        {
            ResetWidgetDefaults(instanceId);
            PopulateInspector(instanceId);
        };
        _inspectorContent.Children.Add(resetBtn);

        string closeLabel = loc.Get("canvas.insp_close");
        var closeBtn = WidgetUiFactory.MakeMiniButton(closeLabel, null, 11);
        closeBtn.Margin = new Thickness(0, 6, 0, 0);
        closeBtn.Padding = new Thickness(8, 5, 8, 5);
        AutomationProperties.SetName(closeBtn, closeLabel);
        closeBtn.Click += (_, _) => _inspectorDrawer.Visibility = Visibility.Collapsed;
        _inspectorContent.Children.Add(closeBtn);
        WidgetUiFactory.ApplyStudioControlStyles(_inspectorContent);
    }

    public bool ToggleFavoriteWidgetType(string typeId)
    {
        if (string.IsNullOrWhiteSpace(typeId)) return false;
        bool added = false;
        _hub.SettingsStore.Update(s =>
        {
            s.FavoriteWidgetTypeIds ??= [];
            int idx = s.FavoriteWidgetTypeIds.FindIndex(x => x.Equals(typeId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) s.FavoriteWidgetTypeIds.RemoveAt(idx);
            else { s.FavoriteWidgetTypeIds.Add(typeId); added = true; }
        });
        return added;
    }

    public void SetGalleryCategoryFilter(string category)
    {
        _galleryCategoryFilter = string.IsNullOrWhiteSpace(category) ? "All" : category;
        _refreshGalleryAction?.Invoke();
    }

    public void SetGalleryActiveTab(bool showActive)
    {
        _galleryShowingActiveTab = showActive;
        _refreshGalleryAction?.Invoke();
    }

    public void ResetWidgetDefaults(string instanceId)
    {
        _controller.UpdateWidgetCustomization(instanceId, w =>
        {
            w.Opacity = 0.94;
            w.Scale = 1.0;
            w.CornerRadius = 16.0;
            w.BorderThickness = 1.0;
            w.BorderlessTransparent = false;
            w.CompactMode = false;
            w.ShowTitle = true;
            w.CustomTitle = null;
            w.FontFamily = "Inter";
            w.FontSizeScale = 1.0;
            w.ThemeOverrideId = null;
            w.ClickThrough = false;
        });
    }

    private void OnThemePaletteApplied(ResolvedThemePalette _, ActiveThemeSource __)
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(() => RebuildWidgets());
    }

    private void OnMonitorOverridesChanged()
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(() => RebuildWidgets());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _controller.SelectionChanged -= SyncSelectionVisuals;
        _controller.GuidesChanged -= RenderGuides;
        _controller.CanvasUpdated -= OnCanvasUpdated;
        ThemeManager.Instance.PaletteApplied -= OnThemePaletteApplied;
        ThemeManager.Instance.FavoritesOrOverridesChanged -= OnMonitorOverridesChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;

        foreach (var f in _frames.Values) f.Dispose();
        _frames.Clear();
        _layerHost.Dispose();
        try { Close(); } catch { }
    }
}
