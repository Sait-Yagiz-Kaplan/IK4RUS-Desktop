using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.DesktopCanvas;

public enum ResizeHandleKind
{
    None,
    North,
    South,
    East,
    West,
    NorthEast,
    NorthWest,
    SouthEast,
    SouthWest
}

public sealed record AlignmentGuideLine(
    bool IsVertical,
    double PositionDip,
    double StartDip,
    double EndDip,
    string Kind);

public sealed record SmartSnapResult(
    double X,
    double Y,
    IReadOnlyList<AlignmentGuideLine> ActiveGuides);

public sealed record MonitorBoundsDip(
    string DeviceName,
    string SlotName,
    bool IsPrimary,
    double VirtualLeftDip,
    double VirtualTopDip,
    double WidthDip,
    double HeightDip,
    double WorkWidthDip,
    double WorkHeightDip,
    double DpiScale);

/// <summary>
/// Deterministic, fully testable controller for the V1.0 Desktop Canvas & Widget Engine (Section 6).
/// Handles:
/// - Multi-monitor topology resolution & disconnected-monitor safe fallback
/// - Grid snapping (4 / 8 / 16 / 24 DIP) & magnetic smart alignment guides
/// - Cross-monitor drag & drop with accurate local DIP coordinate translation
/// - 8-handle free resizing respecting widget descriptor minimums
/// - Multi-select, marquee selection, grouping, Z-order front/back
/// - Copy / Paste / Duplicate / Delete / Undo / Redo
/// - Position lock, click-through, per-widget style customization, multi-instance widgets
/// </summary>
public sealed class DesktopCanvasController
{
    public const double DefaultSmartSnapThresholdDip = 6.0;

    private readonly WidgetRegistry _registry;
    private readonly WidgetLayoutService _layoutService;
    private readonly WidgetHostService _hostService;
    private readonly HashSet<string> _selectedIds = new(StringComparer.OrdinalIgnoreCase);
    private List<WidgetInstanceConfig> _clipboard = [];
    private IReadOnlyList<MonitorBoundsDip> _monitors = [];

    public bool IsEditMode => _hostService.IsEditMode;
    public int GridStepDip => _layoutService.ActiveLayout.GridStepDip;
    public bool CanUndo => _layoutService.CanUndo;
    public bool CanRedo => _layoutService.CanRedo;
    public IReadOnlyCollection<string> SelectedWidgetIds => _selectedIds;
    public IReadOnlyList<MonitorBoundsDip> Monitors => _monitors;
    public IReadOnlyList<AlignmentGuideLine> ActiveGuides { get; private set; } = [];

    public event Action? SelectionChanged;
    public event Action<IReadOnlyList<AlignmentGuideLine>>? GuidesChanged;
    public event Action<DesktopLayoutDocument>? CanvasUpdated;

    public DesktopCanvasController(
        WidgetRegistry registry,
        WidgetLayoutService layoutService,
        WidgetHostService hostService,
        IReadOnlyList<MonitorInfoModel>? initialMonitors = null)
    {
        _registry = registry;
        _layoutService = layoutService;
        _hostService = hostService;
        _layoutService.LayoutChanged += doc => CanvasUpdated?.Invoke(doc);
        if (initialMonitors is not null)
            UpdateMonitors(initialMonitors);
    }

    public void UpdateMonitors(IReadOnlyList<MonitorInfoModel> physicalMonitors)
    {
        var ordered = physicalMonitors.OrderBy(m => m.PixelLeft).ThenBy(m => m.PixelTop).ToList();
        var list = new List<MonitorBoundsDip>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            var m = ordered[i];
            string slot = ordered.Count == 1
                ? "Center"
                : ordered.Count == 2
                    ? (m.IsPrimary ? "Center" : i == 0 ? "Left" : "Right")
                    : i == 0 ? "Left" : i == ordered.Count - 1 ? "Right" : "Center";

            double scale = m.ScaleX > 0 ? m.ScaleX : 1.0;
            list.Add(new MonitorBoundsDip(
                DeviceName: m.DeviceName,
                SlotName: slot,
                IsPrimary: m.IsPrimary,
                VirtualLeftDip: m.PixelLeft / scale,
                VirtualTopDip: m.PixelTop / scale,
                WidthDip: m.DipWidth,
                HeightDip: m.DipHeight,
                WorkWidthDip: m.WorkDipWidth,
                WorkHeightDip: m.WorkDipHeight,
                DpiScale: scale));
        }
        _monitors = list;
        ReconcileDisconnectedMonitors();
    }

    public MonitorBoundsDip ResolveMonitorForWidget(WidgetInstanceConfig widget)
    {
        if (_monitors.Count == 0)
            return new MonitorBoundsDip(@"\\.\DISPLAY1", "Center", true, 0, 0, 1920, 1080, 1920, 1040, 1.0);

        if (!string.IsNullOrWhiteSpace(widget.MonitorDevice))
        {
            var exact = _monitors.FirstOrDefault(m => m.DeviceName.Equals(widget.MonitorDevice, StringComparison.OrdinalIgnoreCase));
            if (exact is not null) return exact;
        }

        if (!string.IsNullOrWhiteSpace(widget.MonitorSlot))
        {
            var bySlot = _monitors.FirstOrDefault(m => m.SlotName.Equals(widget.MonitorSlot, StringComparison.OrdinalIgnoreCase));
            if (bySlot is not null) return bySlot;
        }

        return _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors[0];
    }

    /// <summary>
    /// Ensures no widget is ever lost off-screen after a monitor disconnects or resolution changes.
    /// </summary>
    public int ReconcileDisconnectedMonitors()
    {
        if (_monitors.Count == 0) return 0;
        int relocated = 0;
        bool anyChange = false;

        _layoutService.MutateActiveLayout(doc =>
        {
            foreach (var w in doc.Widgets)
            {
                var target = ResolveMonitorForWidget(w);
                double clampedX = ClampWidgetCoord(w.X, w.Width, target.WorkWidthDip);
                double clampedY = ClampWidgetCoord(w.Y, w.Height, target.WorkHeightDip);
                bool devChanged = !string.Equals(w.MonitorDevice, target.DeviceName, StringComparison.OrdinalIgnoreCase);

                if (devChanged || Math.Abs(clampedX - w.X) > 0.5 || Math.Abs(clampedY - w.Y) > 0.5)
                {
                    w.MonitorDevice = target.DeviceName;
                    w.MonitorSlot = target.SlotName;
                    w.X = clampedX;
                    w.Y = clampedY;
                    relocated++;
                    anyChange = true;
                }
            }
        }, recordUndo: false);

        return anyChange ? relocated : 0;
    }

    public void SetEditMode(bool enabled)
    {
        _hostService.SetEditMode(enabled);
        if (!enabled)
        {
            ClearSelection();
            ClearGuides();
        }
    }

    public void SetGridStep(int stepDip)
    {
        int valid = stepDip is 4 or 8 or 16 or 24 ? stepDip : 8;
        _layoutService.MutateActiveLayout(doc => doc.GridStepDip = valid, recordUndo: false);
    }

    public WidgetInstanceConfig? AddWidget(string widgetTypeId, string? monitorDevice = null, double? x = null, double? y = null) =>
        AddWidgetWithSize(widgetTypeId, monitorDevice, x, y, sizeScale: 1.0);

    public WidgetInstanceConfig? AddWidgetWithSize(
        string widgetTypeId,
        string? monitorDevice = null,
        double? x = null,
        double? y = null,
        double sizeScale = 1.0)
    {
        if (!_registry.TryGet(widgetTypeId, out var desc) || desc is null)
            return null;

        var targetMonitor = !string.IsNullOrWhiteSpace(monitorDevice)
            ? (_monitors.FirstOrDefault(m => m.DeviceName.Equals(monitorDevice, StringComparison.OrdinalIgnoreCase)) ?? ResolvePrimaryMonitor())
            : ResolvePrimaryMonitor();

        double clampedScale = Math.Clamp(sizeScale, 0.7, 1.6);
        double w = Math.Clamp(Math.Round(desc.DefaultWidthDip * clampedScale), desc.MinWidthDip, targetMonitor.WorkWidthDip);
        double h = Math.Clamp(Math.Round(desc.DefaultHeightDip * clampedScale), desc.MinHeightDip, targetMonitor.WorkHeightDip);

        WidgetInstanceConfig? created = null;
        _layoutService.MutateActiveLayout(doc =>
        {
            int nextZ = doc.Widgets.Count == 0 ? 1 : doc.Widgets.Max(wi => wi.ZIndex) + 1;
            int offsetIdx = doc.Widgets.Count(wi => wi.MonitorDevice.Equals(targetMonitor.DeviceName, StringComparison.OrdinalIgnoreCase));
            double px = x ?? WidgetLayoutService.SnapToGrid(48 + (offsetIdx % 6) * 28, doc.GridStepDip);
            double py = y ?? WidgetLayoutService.SnapToGrid(88 + (offsetIdx % 6) * 28, doc.GridStepDip);

            created = new WidgetInstanceConfig
            {
                WidgetTypeId = desc.TypeId,
                MonitorDevice = targetMonitor.DeviceName,
                MonitorSlot = targetMonitor.SlotName,
                X = ClampWidgetCoord(px, w, targetMonitor.WorkWidthDip),
                Y = ClampWidgetCoord(py, h, targetMonitor.WorkHeightDip),
                Width = w,
                Height = h,
                ZIndex = nextZ
            };
            doc.Widgets.Add(created);
        });

        if (created is not null)
        {
            SelectWidget(created.InstanceId, additive: false);
        }
        return created;
    }

    public void RecordUndoCheckpoint() => _layoutService.RecordUndoCheckpoint();

    public IReadOnlyList<WidgetInstanceConfig> GetWidgetsForMonitor(string monitorDevice, string? activeProfileId = null)
    {
        var list = _layoutService.ActiveLayout.Widgets
            .Where(w =>
            {
                var resolved = ResolveMonitorForWidget(w);
                if (!resolved.DeviceName.Equals(monitorDevice, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (!IsEditMode && !w.IsVisible)
                    return false;
                if (!IsEditMode && !string.IsNullOrWhiteSpace(activeProfileId) && w.ActiveProfiles.Count > 0)
                {
                    return w.ActiveProfiles.Any(p => p.Equals(activeProfileId, StringComparison.OrdinalIgnoreCase));
                }
                return true;
            })
            .OrderBy(w => w.ZIndex)
            .ToList();
        return list;
    }

    // ==================== SELECTION & GROUPING ====================

    public void SelectWidget(string instanceId, bool additive)
    {
        if (!additive) _selectedIds.Clear();

        var widget = _layoutService.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (widget is null)
        {
            SelectionChanged?.Invoke();
            return;
        }

        // Selecting any member of a group selects the entire group
        if (!string.IsNullOrWhiteSpace(widget.GroupId))
        {
            foreach (var member in _layoutService.ActiveLayout.Widgets.Where(w =>
                string.Equals(w.GroupId, widget.GroupId, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedIds.Add(member.InstanceId);
            }
        }
        else
        {
            if (additive && _selectedIds.Contains(instanceId))
                _selectedIds.Remove(instanceId);
            else
                _selectedIds.Add(instanceId);
        }
        SelectionChanged?.Invoke();
    }

    public int SelectByMarquee(string monitorDevice, double rectX, double rectY, double rectW, double rectH)
    {
        double left = Math.Min(rectX, rectX + rectW);
        double right = Math.Max(rectX, rectX + rectW);
        double top = Math.Min(rectY, rectY + rectH);
        double bottom = Math.Max(rectY, rectY + rectH);

        _selectedIds.Clear();
        foreach (var w in GetWidgetsForMonitor(monitorDevice))
        {
            bool intersects = w.X < right && (w.X + w.Width) > left && w.Y < bottom && (w.Y + w.Height) > top;
            if (intersects) _selectedIds.Add(w.InstanceId);
        }
        SelectionChanged?.Invoke();
        return _selectedIds.Count;
    }

    public void ClearSelection()
    {
        if (_selectedIds.Count == 0) return;
        _selectedIds.Clear();
        SelectionChanged?.Invoke();
    }

    public string? GroupSelected()
    {
        if (_selectedIds.Count < 2) return null;
        string groupId = "grp-" + Guid.NewGuid().ToString("N")[..8];
        _layoutService.MutateActiveLayout(doc =>
        {
            foreach (var w in doc.Widgets.Where(x => _selectedIds.Contains(x.InstanceId)))
                w.GroupId = groupId;
        });
        return groupId;
    }

    public void UngroupSelected()
    {
        if (_selectedIds.Count == 0) return;
        _layoutService.MutateActiveLayout(doc =>
        {
            foreach (var w in doc.Widgets.Where(x => _selectedIds.Contains(x.InstanceId)))
                w.GroupId = null;
        });
    }

    /// <summary>
    /// Canvas 2.0 Equal-Spacing Distribution (Horizontal): evenly distributes >= 3 selected unlocked widgets
    /// between the leftmost and rightmost selected widgets while preserving outer bounds and monitor clamping.
    /// </summary>
    public bool DistributeSelectedHorizontally()
    {
        if (_selectedIds.Count < 3) return false;
        bool changed = false;
        _layoutService.MutateActiveLayout(doc =>
        {
            var targets = doc.Widgets
                .Where(w => _selectedIds.Contains(w.InstanceId) && !w.IsLocked)
                .OrderBy(w => w.X)
                .ToList();
            if (targets.Count < 3) return;

            double minLeft = targets[0].X;
            double maxRight = targets[^1].X + targets[^1].Width;
            double totalWidgetW = targets.Sum(w => w.Width);
            double gap = (maxRight - minLeft - totalWidgetW) / (targets.Count - 1);

            double cursorX = minLeft + targets[0].Width + gap;
            for (int i = 1; i < targets.Count - 1; i++)
            {
                var mon = ResolveMonitorForWidget(targets[i]);
                double nextX = ClampWidgetCoord(Math.Round(cursorX), targets[i].Width, mon.WorkWidthDip);
                if (Math.Abs(nextX - targets[i].X) > 0.5) changed = true;
                targets[i].X = nextX;
                cursorX += targets[i].Width + gap;
            }
        });
        return changed;
    }

    /// <summary>
    /// Canvas 2.0 Equal-Spacing Distribution (Vertical): evenly distributes >= 3 selected unlocked widgets
    /// between the topmost and bottommost selected widgets while preserving outer bounds and monitor clamping.
    /// </summary>
    public bool DistributeSelectedVertically()
    {
        if (_selectedIds.Count < 3) return false;
        bool changed = false;
        _layoutService.MutateActiveLayout(doc =>
        {
            var targets = doc.Widgets
                .Where(w => _selectedIds.Contains(w.InstanceId) && !w.IsLocked)
                .OrderBy(w => w.Y)
                .ToList();
            if (targets.Count < 3) return;

            double minTop = targets[0].Y;
            double maxBottom = targets[^1].Y + targets[^1].Height;
            double totalWidgetH = targets.Sum(w => w.Height);
            double gap = (maxBottom - minTop - totalWidgetH) / (targets.Count - 1);

            double cursorY = minTop + targets[0].Height + gap;
            for (int i = 1; i < targets.Count - 1; i++)
            {
                var mon = ResolveMonitorForWidget(targets[i]);
                double nextY = ClampWidgetCoord(Math.Round(cursorY), targets[i].Height, mon.WorkHeightDip);
                if (Math.Abs(nextY - targets[i].Y) > 0.5) changed = true;
                targets[i].Y = nextY;
                cursorY += targets[i].Height + gap;
            }
        });
        return changed;
    }

    // ==================== DRAG, CROSS-MONITOR MOVE & SMART ALIGNMENT ====================

    public SmartSnapResult ComputeSmartAlignment(
        WidgetInstanceConfig moving,
        double proposedX,
        double proposedY,
        bool snapToGrid = true,
        double thresholdDip = DefaultSmartSnapThresholdDip)
    {
        var mon = ResolveMonitorForWidget(moving);
        double x = snapToGrid ? WidgetLayoutService.SnapToGrid(proposedX, GridStepDip) : proposedX;
        double y = snapToGrid ? WidgetLayoutService.SnapToGrid(proposedY, GridStepDip) : proposedY;

        var guides = new List<AlignmentGuideLine>();
        var siblings = _layoutService.ActiveLayout.Widgets
            .Where(w => !w.InstanceId.Equals(moving.InstanceId, StringComparison.OrdinalIgnoreCase) &&
                        ResolveMonitorForWidget(w).DeviceName.Equals(mon.DeviceName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Candidate X snap targets: monitor center + sibling left/center/right
        double bestDx = thresholdDip + 1;
        double? snappedX = null;
        AlignmentGuideLine? bestVGuide = null;

        void TryVerticalTarget(double targetLineX, double candidateX, double minY, double maxY, string kind)
        {
            double diff = Math.Abs(proposedX - candidateX);
            if (diff <= thresholdDip && diff < bestDx)
            {
                bestDx = diff;
                snappedX = candidateX;
                bestVGuide = new AlignmentGuideLine(IsVertical: true, targetLineX, minY, maxY, kind);
            }
        }

        // Monitor horizontal center guide
        double monCenterX = mon.WorkWidthDip / 2.0;
        TryVerticalTarget(monCenterX, monCenterX - moving.Width / 2.0, 0, mon.WorkHeightDip, "MonitorCenterX");

        foreach (var s in siblings)
        {
            double minY = Math.Min(proposedY, s.Y);
            double maxY = Math.Max(proposedY + moving.Height, s.Y + s.Height);
            TryVerticalTarget(s.X, s.X, minY, maxY, "Left");
            TryVerticalTarget(s.X + s.Width, s.X + s.Width - moving.Width, minY, maxY, "Right");
            TryVerticalTarget(s.X + s.Width / 2.0, s.X + s.Width / 2.0 - moving.Width / 2.0, minY, maxY, "CenterX");
            TryVerticalTarget(s.X + s.Width, s.X + s.Width, minY, maxY, "EdgeFlush");
        }

        if (snappedX.HasValue && bestVGuide is not null)
        {
            x = snappedX.Value;
            guides.Add(bestVGuide);
        }

        // Candidate Y snap targets: monitor center + sibling top/center/bottom
        double bestDy = thresholdDip + 1;
        double? snappedY = null;
        AlignmentGuideLine? bestHGuide = null;

        void TryHorizontalTarget(double targetLineY, double candidateY, double minX, double maxX, string kind)
        {
            double diff = Math.Abs(proposedY - candidateY);
            if (diff <= thresholdDip && diff < bestDy)
            {
                bestDy = diff;
                snappedY = candidateY;
                bestHGuide = new AlignmentGuideLine(IsVertical: false, targetLineY, minX, maxX, kind);
            }
        }

        double monCenterY = mon.WorkHeightDip / 2.0;
        TryHorizontalTarget(monCenterY, monCenterY - moving.Height / 2.0, 0, mon.WorkWidthDip, "MonitorCenterY");

        foreach (var s in siblings)
        {
            double minX = Math.Min(x, s.X);
            double maxX = Math.Max(x + moving.Width, s.X + s.Width);
            TryHorizontalTarget(s.Y, s.Y, minX, maxX, "Top");
            TryHorizontalTarget(s.Y + s.Height, s.Y + s.Height - moving.Height, minX, maxX, "Bottom");
            TryHorizontalTarget(s.Y + s.Height / 2.0, s.Y + s.Height / 2.0 - moving.Height / 2.0, minX, maxX, "CenterY");
            TryHorizontalTarget(s.Y + s.Height, s.Y + s.Height, minX, maxX, "EdgeFlush");
        }

        if (snappedY.HasValue && bestHGuide is not null)
        {
            y = snappedY.Value;
            guides.Add(bestHGuide);
        }

        x = ClampWidgetCoord(x, moving.Width, mon.WorkWidthDip);
        y = ClampWidgetCoord(y, moving.Height, mon.WorkHeightDip);
        return new SmartSnapResult(x, y, guides);
    }

    public bool MoveWidget(string instanceId, double deltaX, double deltaY, bool snapToGrid = true, bool recordUndo = true)
    {
        var anchor = _layoutService.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (anchor is null || anchor.IsLocked) return false;

        // Determine all widgets moving together (multi-selection or same group)
        var targetIds = ResolveMoveSet(anchor);
        var snap = ComputeSmartAlignment(anchor, anchor.X + deltaX, anchor.Y + deltaY, snapToGrid);
        double actualDx = snap.X - anchor.X;
        double actualDy = snap.Y - anchor.Y;

        // Clamp delta uniformly across all unlocked members in the move set so groups never distort at monitor edges
        var movingMembers = _layoutService.ActiveLayout.Widgets
            .Where(x => targetIds.Contains(x.InstanceId) && !x.IsLocked)
            .ToList();
        if (movingMembers.Count > 1)
        {
            double minDx = double.NegativeInfinity, maxDx = double.PositiveInfinity;
            double minDy = double.NegativeInfinity, maxDy = double.PositiveInfinity;
            foreach (var m in movingMembers)
            {
                var mon = ResolveMonitorForWidget(m);
                minDx = Math.Max(minDx, -m.X);
                maxDx = Math.Min(maxDx, Math.Max(0, mon.WorkWidthDip - m.Width) - m.X);
                minDy = Math.Max(minDy, -m.Y);
                maxDy = Math.Min(maxDy, Math.Max(0, mon.WorkHeightDip - m.Height) - m.Y);
            }
            if (minDx <= maxDx) actualDx = Math.Clamp(actualDx, minDx, maxDx);
            if (minDy <= maxDy) actualDy = Math.Clamp(actualDy, minDy, maxDy);
        }

        ActiveGuides = snap.ActiveGuides;
        GuidesChanged?.Invoke(ActiveGuides);

        _layoutService.MutateActiveLayout(doc =>
        {
            foreach (var w in doc.Widgets.Where(x => targetIds.Contains(x.InstanceId) && !x.IsLocked))
            {
                var mon = ResolveMonitorForWidget(w);
                w.X = ClampWidgetCoord(w.X + actualDx, w.Width, mon.WorkWidthDip);
                w.Y = ClampWidgetCoord(w.Y + actualDy, w.Height, mon.WorkHeightDip);
            }
        }, recordUndo);

        return true;
    }

    /// <summary>
    /// Moves a widget (and its group/selection) across physical monitors using virtual desktop DIP coordinates,
    /// preserving relative group offsets inside ONE undo step.
    /// </summary>
    public bool MoveWidgetToVirtualPoint(string instanceId, double virtualX, double virtualY, bool snapToGrid = true, bool recordUndo = true)
    {
        var anchor = _layoutService.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (anchor is null || anchor.IsLocked) return false;

        var destMon = FindMonitorContainingVirtualPoint(virtualX + anchor.Width / 2.0, virtualY + anchor.Height / 2.0)
                      ?? ResolveMonitorForWidget(anchor);

        double localX = virtualX - destMon.VirtualLeftDip;
        double localY = virtualY - destMon.VirtualTopDip;
        if (snapToGrid)
        {
            localX = WidgetLayoutService.SnapToGrid(localX, GridStepDip);
            localY = WidgetLayoutService.SnapToGrid(localY, GridStepDip);
        }

        double clampedX = ClampWidgetCoord(localX, anchor.Width, destMon.WorkWidthDip);
        double clampedY = ClampWidgetCoord(localY, anchor.Height, destMon.WorkHeightDip);
        var targetIds = ResolveMoveSet(anchor);
        double anchorOrigX = anchor.X;
        double anchorOrigY = anchor.Y;

        _layoutService.MutateActiveLayout(doc =>
        {
            foreach (var w in doc.Widgets.Where(x => targetIds.Contains(x.InstanceId) && !x.IsLocked))
            {
                double relX = w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase) ? 0.0 : (w.X - anchorOrigX);
                double relY = w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase) ? 0.0 : (w.Y - anchorOrigY);
                w.MonitorDevice = destMon.DeviceName;
                w.MonitorSlot = destMon.SlotName;
                w.X = ClampWidgetCoord(clampedX + relX, w.Width, destMon.WorkWidthDip);
                w.Y = ClampWidgetCoord(clampedY + relY, w.Height, destMon.WorkHeightDip);
            }
        }, recordUndo);

        return true;
    }

    /// <summary>
    /// Resizes a single widget OR scales all widgets in its group / multi-selection proportionally
    /// together within ONE undo step, respecting every widget's descriptor minimums and monitor bounds.
    /// </summary>
    public bool ResizeWidget(string instanceId, ResizeHandleKind handle, double deltaX, double deltaY, bool snapToGrid = true, bool recordUndo = true)
    {
        if (handle == ResizeHandleKind.None) return false;
        var current = _layoutService.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (current is null || current.IsLocked) return false;

        var targetIds = ResolveMoveSet(current);
        var unlockedMembers = _layoutService.ActiveLayout.Widgets
            .Where(w => targetIds.Contains(w.InstanceId) && !w.IsLocked)
            .ToList();
        if (unlockedMembers.Count == 0) return false;

        if (unlockedMembers.Count > 1)
        {
            return ResizeGroupMembersTogether(unlockedMembers, handle, deltaX, deltaY, snapToGrid, recordUndo);
        }

        _registry.TryGet(current.WidgetTypeId, out var desc);
        double minW = desc?.MinWidthDip ?? 120.0;
        double minH = desc?.MinHeightDip ?? 60.0;
        var mon = ResolveMonitorForWidget(current);

        double x = current.X, y = current.Y, w = current.Width, h = current.Height;

        if (handle is ResizeHandleKind.East or ResizeHandleKind.NorthEast or ResizeHandleKind.SouthEast)
            w += deltaX;
        if (handle is ResizeHandleKind.South or ResizeHandleKind.SouthEast or ResizeHandleKind.SouthWest)
            h += deltaY;
        if (handle is ResizeHandleKind.West or ResizeHandleKind.NorthWest or ResizeHandleKind.SouthWest)
        {
            double newW = Math.Max(minW, w - deltaX);
            x += (w - newW);
            w = newW;
        }
        if (handle is ResizeHandleKind.North or ResizeHandleKind.NorthEast or ResizeHandleKind.NorthWest)
        {
            double newH = Math.Max(minH, h - deltaY);
            y += (h - newH);
            h = newH;
        }

        if (snapToGrid)
        {
            x = WidgetLayoutService.SnapToGrid(x, GridStepDip);
            y = WidgetLayoutService.SnapToGrid(y, GridStepDip);
            w = WidgetLayoutService.SnapToGrid(w, GridStepDip);
            h = WidgetLayoutService.SnapToGrid(h, GridStepDip);
        }

        w = Math.Clamp(w, minW, mon.WorkWidthDip);
        h = Math.Clamp(h, minH, mon.WorkHeightDip);
        x = ClampWidgetCoord(x, w, mon.WorkWidthDip);
        y = ClampWidgetCoord(y, h, mon.WorkHeightDip);

        _layoutService.MutateActiveLayout(doc =>
        {
            var target = doc.Widgets.FirstOrDefault(item => item.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
            if (target is null) return;
            target.X = x;
            target.Y = y;
            target.Width = w;
            target.Height = h;
        }, recordUndo);

        return true;
    }

    private bool ResizeGroupMembersTogether(
        List<WidgetInstanceConfig> members,
        ResizeHandleKind handle,
        double deltaX,
        double deltaY,
        bool snapToGrid,
        bool recordUndo)
    {
        double boxLeft = members.Min(m => m.X);
        double boxTop = members.Min(m => m.Y);
        double boxRight = members.Max(m => m.X + m.Width);
        double boxBottom = members.Max(m => m.Y + m.Height);
        double oldBoxW = Math.Max(1.0, boxRight - boxLeft);
        double oldBoxH = Math.Max(1.0, boxBottom - boxTop);

        double newLeft = boxLeft, newTop = boxTop, newBoxW = oldBoxW, newBoxH = oldBoxH;
        if (handle is ResizeHandleKind.East or ResizeHandleKind.NorthEast or ResizeHandleKind.SouthEast)
            newBoxW = Math.Max(80.0, oldBoxW + deltaX);
        if (handle is ResizeHandleKind.South or ResizeHandleKind.SouthEast or ResizeHandleKind.SouthWest)
            newBoxH = Math.Max(60.0, oldBoxH + deltaY);
        if (handle is ResizeHandleKind.West or ResizeHandleKind.NorthWest or ResizeHandleKind.SouthWest)
        {
            newBoxW = Math.Max(80.0, oldBoxW - deltaX);
            newLeft = boxRight - newBoxW;
        }
        if (handle is ResizeHandleKind.North or ResizeHandleKind.NorthEast or ResizeHandleKind.NorthWest)
        {
            newBoxH = Math.Max(60.0, oldBoxH - deltaY);
            newTop = boxBottom - newBoxH;
        }

        double scaleX = newBoxW / oldBoxW;
        double scaleY = newBoxH / oldBoxH;

        var computed = new Dictionary<string, (double X, double Y, double W, double H)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in members)
        {
            _registry.TryGet(m.WidgetTypeId, out var desc);
            double minW = desc?.MinWidthDip ?? 120.0;
            double minH = desc?.MinHeightDip ?? 60.0;
            var mon = ResolveMonitorForWidget(m);

            double nx = newLeft + (m.X - boxLeft) * scaleX;
            double ny = newTop + (m.Y - boxTop) * scaleY;
            double nw = m.Width * scaleX;
            double nh = m.Height * scaleY;

            if (snapToGrid)
            {
                nx = WidgetLayoutService.SnapToGrid(nx, GridStepDip);
                ny = WidgetLayoutService.SnapToGrid(ny, GridStepDip);
                nw = WidgetLayoutService.SnapToGrid(nw, GridStepDip);
                nh = WidgetLayoutService.SnapToGrid(nh, GridStepDip);
            }

            nw = Math.Clamp(nw, minW, mon.WorkWidthDip);
            nh = Math.Clamp(nh, minH, mon.WorkHeightDip);
            nx = ClampWidgetCoord(nx, nw, mon.WorkWidthDip);
            ny = ClampWidgetCoord(ny, nh, mon.WorkHeightDip);
            computed[m.InstanceId] = (nx, ny, nw, nh);
        }

        _layoutService.MutateActiveLayout(doc =>
        {
            foreach (var w in doc.Widgets)
            {
                if (computed.TryGetValue(w.InstanceId, out var rect))
                {
                    w.X = rect.X;
                    w.Y = rect.Y;
                    w.Width = rect.W;
                    w.Height = rect.H;
                }
            }
        }, recordUndo);

        return true;
    }

    public bool ResizeWidgetToPreset(string instanceId, string sizePreset)
    {
        var current = _layoutService.ActiveLayout.Widgets.FirstOrDefault(w => w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
        if (current is null || current.IsLocked) return false;
        _registry.TryGet(current.WidgetTypeId, out var desc);
        double baseW = desc?.DefaultWidthDip ?? 280.0;
        double baseH = desc?.DefaultHeightDip ?? 160.0;
        double minW = desc?.MinWidthDip ?? 120.0;
        double minH = desc?.MinHeightDip ?? 60.0;
        double factor = (sizePreset ?? "M").Trim().ToUpperInvariant() switch
        {
            "S" => 0.85,
            "L" => 1.25,
            _ => 1.0
        };
        var mon = ResolveMonitorForWidget(current);
        double targetW = Math.Clamp(WidgetLayoutService.SnapToGrid(Math.Round(baseW * factor), GridStepDip), minW, mon.WorkWidthDip);
        double targetH = Math.Clamp(WidgetLayoutService.SnapToGrid(Math.Round(baseH * factor), GridStepDip), minH, mon.WorkHeightDip);

        _layoutService.MutateActiveLayout(doc =>
        {
            var t = doc.Widgets.FirstOrDefault(w => w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
            if (t is null) return;
            t.Width = targetW;
            t.Height = targetH;
            t.X = ClampWidgetCoord(t.X, targetW, mon.WorkWidthDip);
            t.Y = ClampWidgetCoord(t.Y, targetH, mon.WorkHeightDip);
        });
        return true;
    }

    public void ClearGuides()
    {
        if (ActiveGuides.Count == 0) return;
        ActiveGuides = [];
        GuidesChanged?.Invoke(ActiveGuides);
    }

    // ==================== Z-ORDER, COPY/DUPLICATE/DELETE, LOCK, CLICK-THROUGH, STYLE ====================

    public void BringToFront(IEnumerable<string>? ids = null)
    {
        var set = ResolveIdSet(ids);
        if (set.Count == 0) return;
        _layoutService.MutateActiveLayout(doc =>
        {
            int maxZ = doc.Widgets.Count == 0 ? 0 : doc.Widgets.Max(w => w.ZIndex);
            foreach (var w in doc.Widgets.Where(x => set.Contains(x.InstanceId)).OrderBy(x => x.ZIndex))
                w.ZIndex = ++maxZ;
            NormalizeZOrder(doc);
        });
    }

    public void SendToBack(IEnumerable<string>? ids = null)
    {
        var set = ResolveIdSet(ids);
        if (set.Count == 0) return;
        _layoutService.MutateActiveLayout(doc =>
        {
            int minZ = doc.Widgets.Count == 0 ? 0 : doc.Widgets.Min(w => w.ZIndex);
            foreach (var w in doc.Widgets.Where(x => set.Contains(x.InstanceId)).OrderByDescending(x => x.ZIndex))
                w.ZIndex = --minZ;
            NormalizeZOrder(doc);
        });
    }

    public int CopySelected()
    {
        if (_selectedIds.Count == 0) return 0;
        _clipboard = _layoutService.ActiveLayout.Widgets
            .Where(w => _selectedIds.Contains(w.InstanceId))
            .Select(w => w.DeepClone(newInstanceId: false))
            .ToList();
        return _clipboard.Count;
    }

    public IReadOnlyList<WidgetInstanceConfig> Paste(double offsetDip = 24.0)
    {
        if (_clipboard.Count == 0) return [];
        var pasted = new List<WidgetInstanceConfig>();
        _layoutService.MutateActiveLayout(doc =>
        {
            int maxZ = doc.Widgets.Count == 0 ? 0 : doc.Widgets.Max(w => w.ZIndex);
            foreach (var item in _clipboard)
            {
                var clone = item.DeepClone(newInstanceId: true);
                clone.GroupId = null;
                clone.IsLocked = false;
                var mon = ResolveMonitorForWidget(clone);
                clone.X = ClampWidgetCoord(clone.X + offsetDip, clone.Width, mon.WorkWidthDip);
                clone.Y = ClampWidgetCoord(clone.Y + offsetDip, clone.Height, mon.WorkHeightDip);
                clone.ZIndex = ++maxZ;
                doc.Widgets.Add(clone);
                pasted.Add(clone);
            }
        });

        _selectedIds.Clear();
        foreach (var p in pasted) _selectedIds.Add(p.InstanceId);
        SelectionChanged?.Invoke();
        return pasted;
    }

    public IReadOnlyList<WidgetInstanceConfig> DuplicateSelected(double offsetDip = 24.0)
    {
        if (CopySelected() == 0) return [];
        return Paste(offsetDip);
    }

    public int DeleteSelected()
    {
        if (_selectedIds.Count == 0) return 0;
        int removed = 0;
        var toDelete = _selectedIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _layoutService.MutateActiveLayout(doc =>
        {
            removed = doc.Widgets.RemoveAll(w => toDelete.Contains(w.InstanceId));
            NormalizeZOrder(doc);
        });
        foreach (var id in toDelete) _hostService.UnmountWidget(id);
        _selectedIds.Clear();
        SelectionChanged?.Invoke();
        return removed;
    }

    public void ToggleLock(IEnumerable<string>? ids = null)
    {
        var set = ResolveIdSet(ids);
        if (set.Count == 0) return;
        _layoutService.MutateActiveLayout(doc =>
        {
            foreach (var w in doc.Widgets.Where(x => set.Contains(x.InstanceId)))
                w.IsLocked = !w.IsLocked;
        });
    }

    public void ToggleClickThrough(IEnumerable<string>? ids = null)
    {
        var set = ResolveIdSet(ids);
        if (set.Count == 0) return;
        _layoutService.MutateActiveLayout(doc =>
        {
            foreach (var w in doc.Widgets.Where(x => set.Contains(x.InstanceId)))
                w.ClickThrough = !w.ClickThrough;
        });
    }

    public bool UpdateWidgetCustomization(string instanceId, Action<WidgetInstanceConfig> applyChanges)
    {
        bool found = false;
        _layoutService.MutateActiveLayout(doc =>
        {
            var target = doc.Widgets.FirstOrDefault(w => w.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
            if (target is null) return;
            applyChanges(target);
            found = true;
        });
        return found;
    }

    public bool Undo() => _layoutService.Undo();
    public bool Redo() => _layoutService.Redo();

    private HashSet<string> ResolveMoveSet(WidgetInstanceConfig anchor)
    {
        if (_selectedIds.Contains(anchor.InstanceId))
            return _selectedIds.ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(anchor.GroupId))
        {
            return _layoutService.ActiveLayout.Widgets
                .Where(w => string.Equals(w.GroupId, anchor.GroupId, StringComparison.OrdinalIgnoreCase))
                .Select(w => w.InstanceId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { anchor.InstanceId };
    }

    private HashSet<string> ResolveIdSet(IEnumerable<string>? ids)
    {
        if (ids is not null)
            return ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _selectedIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private MonitorBoundsDip ResolvePrimaryMonitor() =>
        _monitors.FirstOrDefault(m => m.IsPrimary) ??
        _monitors.FirstOrDefault() ??
        new MonitorBoundsDip(@"\\.\DISPLAY1", "Center", true, 0, 0, 1920, 1080, 1920, 1040, 1.0);

    private MonitorBoundsDip? FindMonitorContainingVirtualPoint(double vx, double vy)
    {
        var exact = _monitors.FirstOrDefault(m =>
            vx >= m.VirtualLeftDip && vx < m.VirtualLeftDip + m.WidthDip &&
            vy >= m.VirtualTopDip && vy < m.VirtualTopDip + m.HeightDip);
        if (exact is not null) return exact;

        // Nearest monitor by center distance if dragged slightly outside bounds
        return _monitors
            .OrderBy(m =>
            {
                double cx = m.VirtualLeftDip + m.WidthDip / 2.0;
                double cy = m.VirtualTopDip + m.HeightDip / 2.0;
                return (vx - cx) * (vx - cx) + (vy - cy) * (vy - cy);
            })
            .FirstOrDefault();
    }

    private static double ClampWidgetCoord(double val, double size, double bound)
    {
        double max = Math.Max(0, bound - size);
        return Math.Clamp(val, 0, max);
    }

    private static void NormalizeZOrder(DesktopLayoutDocument doc)
    {
        int z = 1;
        foreach (var w in doc.Widgets.OrderBy(w => w.ZIndex))
            w.ZIndex = z++;
    }
}
