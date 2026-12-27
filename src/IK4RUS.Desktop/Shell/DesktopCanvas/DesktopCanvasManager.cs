using IK4RUS.Desktop.Core.DesktopCanvas;
using IK4RUS.Desktop.Core.Monitors;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

/// <summary>
/// Coordinates per-monitor DesktopCanvasWindow surfaces across all physical displays dynamically
/// detected by MonitorService, handling Edit Mode (Alt+Shift+E), Explorer restart recovery,
/// monitor hotplug reconciliation, and Gaming/Screen-Off pausing (Section 6).
/// </summary>
public sealed class DesktopCanvasManager : IDisposable
{
    private readonly Ik4rusServiceHub _hub;
    private readonly DesktopCanvasController _controller;
    private readonly WidgetViewFactory _viewFactory;
    private readonly Dictionary<string, DesktopCanvasWindow> _windows = new(StringComparer.OrdinalIgnoreCase);
    private bool _enabled = true;
    private bool _reconciling;
    private bool _disposed;

    public DesktopCanvasController Controller => _controller;
    public bool IsEditMode => _controller.IsEditMode;
    public int ActiveMonitorSurfaceCount => _windows.Count;

    public DesktopCanvasManager(Ik4rusServiceHub hub)
    {
        _hub = hub;
        _viewFactory = new WidgetViewFactory(hub);
        _controller = new DesktopCanvasController(
            hub.WidgetRegistry,
            hub.WidgetLayout,
            hub.WidgetHost,
            hub.DesktopIntegration.GetCurrentMonitors());

        _controller.CanvasUpdated += OnControllerCanvasUpdated;
        _hub.DesktopIntegration.TopologyChanged += OnTopologyChanged;
        _hub.DesktopIntegration.ExplorerRestarted += OnExplorerRestarted;
        _hub.Performance.PolicyChanged += OnPerformancePolicyChanged;
        _hub.Profiles.ProfileChanged += OnProfileChanged;
    }

    private void OnControllerCanvasUpdated(DesktopLayoutDocument _) => RefreshAllSurfaces();
    private void OnProfileChanged(SmartProfileDefinition _, bool __) => RefreshAllSurfaces();

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (!enabled)
        {
            SetEditMode(false);
            CloseAllSurfaces();
            return;
        }
        EnsureSurfacesIfNeeded();
    }

    public void ToggleEditMode() => SetEditMode(!_controller.IsEditMode);

    public void SetEditMode(bool enabled)
    {
        if (!_enabled && enabled) return;
        _controller.SetEditMode(enabled);
        EnsureSurfacesIfNeeded();
        foreach (var w in _windows.Values)
            w.ApplyEditMode(enabled);
    }

    public void EnsureSurfacesIfNeeded()
    {
        if (_disposed || !_enabled) return;
        if (_hub.WidgetLayout.ActiveLayout.Widgets.Count == 0 && !_controller.IsEditMode)
        {
            // Keep zero idle canvas windows when user has not placed any widgets yet
            CloseAllSurfaces();
            return;
        }
        EnsureRequiredMonitorSurfaces();
    }

    /// <summary>
    /// Memory-efficient multi-monitor surface manager:
    /// - In Edit Mode, opens DesktopCanvasWindow on every connected monitor so users can drag widgets across displays.
    /// - Outside Edit Mode, opens/retains transparent surfaces ONLY on monitors that actually host >= 1 widget
    ///   for the active profile, closing empty monitor surfaces immediately to avoid wasted D3D layered backing RAM.
    /// </summary>
    private void EnsureRequiredMonitorSurfaces()
    {
        if (_reconciling) return;
        _reconciling = true;
        try
        {
            var monitors = _hub.DesktopIntegration.GetCurrentMonitors();
            string activeProfile = _hub.Profiles.ActiveProfile.Id;
            bool isEdit = _controller.IsEditMode;

            var neededMonitors = isEdit
                ? monitors
                : monitors.Where(m => _controller.GetWidgetsForMonitor(m.DeviceName, activeProfile).Count > 0).ToList();

            var neededDevices = neededMonitors.Select(m => m.DeviceName).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (string stale in _windows.Keys.Where(k => !neededDevices.Contains(k)).ToList())
            {
                _windows[stale].Dispose();
                _windows.Remove(stale);
            }

            foreach (var mon in neededMonitors)
            {
                if (!_windows.TryGetValue(mon.DeviceName, out var win))
                {
                    win = new DesktopCanvasWindow(mon, _controller, _hub, _viewFactory);
                    win.ExitEditModeRequested += () => SetEditMode(false);
                    _windows[mon.DeviceName] = win;
                    win.Show();
                }
                win.PositionExactMonitorWorkArea();
                win.RebuildWidgets(activeProfile);
                win.ApplyEditMode(isEdit);
            }
        }
        finally
        {
            _reconciling = false;
        }
    }

    private void RefreshAllSurfaces()
    {
        if (_disposed || !_enabled) return;
        EnsureSurfacesIfNeeded();
    }

    private void OnTopologyChanged(IReadOnlyList<MonitorInfoModel> monitors)
    {
        if (_disposed || !_enabled) return;
        _controller.UpdateMonitors(monitors);
        EnsureSurfacesIfNeeded();
    }

    private void OnExplorerRestarted()
    {
        if (_disposed) return;
        foreach (var win in _windows.Values)
            win.LayerHost.ReattachAfterShellEvent();
    }

    private void OnPerformancePolicyChanged(PerformancePolicySnapshot policy)
    {
        if (_disposed) return;
        foreach (var win in _windows.Values)
        {
            if (policy.ShouldPauseWidgets) win.PauseAllWidgets();
            else win.ResumeAllWidgets();
        }
    }

    private void CloseAllSurfaces()
    {
        foreach (var win in _windows.Values) win.Dispose();
        _windows.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _controller.CanvasUpdated -= OnControllerCanvasUpdated;
        _hub.DesktopIntegration.TopologyChanged -= OnTopologyChanged;
        _hub.DesktopIntegration.ExplorerRestarted -= OnExplorerRestarted;
        _hub.Performance.PolicyChanged -= OnPerformancePolicyChanged;
        _hub.Profiles.ProfileChanged -= OnProfileChanged;
        CloseAllSurfaces();
    }
}
