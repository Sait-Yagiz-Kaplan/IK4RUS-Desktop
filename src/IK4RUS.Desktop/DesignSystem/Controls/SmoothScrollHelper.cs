using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IK4RUS.Desktop.Animation;

namespace IK4RUS.Desktop.DesignSystem.Controls;

/// <summary>
/// Design System 2.0 smooth pixel scrolling attached behavior for ScrollViewers.
/// Smooths mouse-wheel scrolling in gentle damped steps while automatically falling back
/// to direct instant scrolling when Reduced Motion is active.
/// </summary>
public static class SmoothScrollBehavior
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(SmoothScrollBehavior),
        new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv) return;
        sv.PreviewMouseWheel -= OnPreviewMouseWheel;
        if (e.NewValue is true)
        {
            sv.CanContentScroll = false;
            sv.PanningMode = PanningMode.VerticalOnly;
            sv.PreviewMouseWheel += OnPreviewMouseWheel;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv || sv.ScrollableHeight <= 0.5) return;
        double delta = -e.Delta * 0.42;
        double target = Math.Clamp(sv.VerticalOffset + delta, 0.0, sv.ScrollableHeight);
        if (MotionEngine.IsReducedMotionActive)
        {
            sv.ScrollToVerticalOffset(target);
            e.Handled = true;
            return;
        }

        // Smooth 3-step micro-interpolated glide without creating unmanaged timer leaks
        double start = sv.VerticalOffset;
        double step1 = start + (target - start) * 0.45;
        double step2 = start + (target - start) * 0.80;
        sv.ScrollToVerticalOffset(step1);
        sv.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
        {
            sv.ScrollToVerticalOffset(step2);
            sv.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
                sv.ScrollToVerticalOffset(target));
        });
        e.Handled = true;
    }
}
