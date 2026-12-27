using System.Diagnostics;
using System.Windows.Threading;
using IK4RUS.Desktop.Animation;

namespace IK4RUS.Desktop.DesignSystem.Themes;

/// <summary>
/// Smoothly interpolates between two ResolvedThemePalettes over 250–400 ms (theme switch)
/// or ~800 ms (Album Sync) using a single reusable DispatcherTimer.
/// Cancels cleanly on rapid transitions (500+ consecutive switches without timer accumulation).
/// </summary>
public sealed class ThemeTransitionService : IDisposable
{
    private readonly Dispatcher? _dispatcher;
    private DispatcherTimer? _timer;
    private readonly Stopwatch _sw = new();

    private ResolvedThemePalette? _from;
    private ResolvedThemePalette? _to;
    private Action<ResolvedThemePalette>? _applyStep;
    private Action? _onCompleted;
    private double _durationMs;
    private bool _disposed;

    public bool IsTransitioning => _timer?.IsEnabled == true;

    public ThemeTransitionService(Dispatcher? dispatcher = null)
    {
        _dispatcher = dispatcher;
    }

    public void Transition(
        ResolvedThemePalette from,
        ResolvedThemePalette to,
        int requestedDurationMs,
        Action<ResolvedThemePalette> applyStep,
        Action? onCompleted = null)
    {
        if (_disposed) return;

        Stop();

        int effectiveMs = MotionEngine.IsReducedMotionActive || requestedDurationMs <= 0
            ? 0
            : Math.Clamp((int)Math.Round(requestedDurationMs * MotionEngine.AnimationSpeedScale), 80, 1200);

        if (effectiveMs <= 0)
        {
            applyStep(to);
            onCompleted?.Invoke();
            return;
        }

        var disp = _dispatcher ?? System.Windows.Application.Current?.Dispatcher;
        if (disp is null || disp.HasShutdownStarted)
        {
            applyStep(to);
            onCompleted?.Invoke();
            return;
        }

        _from = from;
        _to = to;
        _applyStep = applyStep;
        _onCompleted = onCompleted;
        _durationMs = effectiveMs;
        _sw.Restart();

        _timer ??= new DispatcherTimer(DispatcherPriority.Render, disp)
        {
            Interval = TimeSpan.FromMilliseconds(16) // ~60 FPS smooth transition
        };
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public void Stop()
    {
        if (_timer is not null && _timer.IsEnabled)
        {
            _timer.Stop();
        }
        _sw.Reset();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_from is null || _to is null || _applyStep is null)
        {
            Stop();
            return;
        }

        double rawT = Math.Clamp(_sw.Elapsed.TotalMilliseconds / _durationMs, 0.0, 1.0);
        // Cubic ease-out for calm premium settling
        double u = 1.0 - rawT;
        double eased = 1.0 - (u * u * u);

        var current = rawT >= 1.0 ? _to : ResolvedThemePalette.Lerp(_from, _to, eased);
        _applyStep(current);

        if (rawT >= 1.0)
        {
            var done = _onCompleted;
            Stop();
            done?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        if (_timer is not null)
        {
            _timer.Tick -= OnTick;
            _timer = null;
        }
    }
}
