using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using IK4RUS.Desktop.DesignSystem;

namespace IK4RUS.Desktop.Animation;

/// <summary>
/// Continuous, interruptible, GPU-composited motion engine for IK4RUS Desktop V0.1.5.
/// - Honors Windows reduced-motion setting (SystemParameters.ClientAreaAnimation) + user override.
/// - Reverses cleanly from current animated value (no snapping/restarting on rapid toggles).
/// - Zero perpetual loops.
/// </summary>
public static class MotionEngine
{
    public static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    public static readonly IEasingFunction EaseOutCrisp = new QuinticEase { EasingMode = EasingMode.EaseOut };
    public static readonly IEasingFunction EaseInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };
    public static readonly IEasingFunction SpringGentle = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.06 };

    /// <summary>
    /// Optional explicit user override from Settings -> Appearance -> Reduce motion.
    /// </summary>
    public static bool UserReduceMotion { get; set; }

    /// <summary>
    /// Configurable animation speed multiplier (0.5 = faster/snappier, 1.0 = default, 1.5 = slower/relaxed).
    /// </summary>
    public static double AnimationSpeedScale { get; set; } = 1.0;

    /// <summary>
    /// True when Windows client-area animations are disabled OR user enabled Reduced Motion.
    /// </summary>
    public static bool IsReducedMotionActive => UserReduceMotion || !SystemParameters.ClientAreaAnimation;

    public static bool IsWindowsAnimationEnabled => SystemParameters.ClientAreaAnimation;

    private static Duration GetDuration(int ms)
    {
        if (IsReducedMotionActive)
        {
            return new Duration(TimeSpan.FromMilliseconds(Math.Min(ms, 70)));
        }
        double scaled = Math.Clamp(ms * Math.Clamp(AnimationSpeedScale, 0.4, 2.0), 40.0, 900.0);
        return new Duration(TimeSpan.FromMilliseconds(scaled));
    }

    /// <summary>
    /// Opens Command Space with scale 0.965 -> 1.0, opacity 0 -> 1, translateY 12 -> 0 (320ms).
    /// Interruptible from current state if rapidly toggled.
    /// </summary>
    public static void AnimatePanelOpen(UIElement root, double translateYStart = 12.0, int durationMs = DesignTokens.PanelOpenMs)
    {
        EnsureCompositeTransforms(root, out var scale, out var translate, originY: 0.25);

        if (IsReducedMotionActive)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            scale.ScaleX = 1.0;
            scale.ScaleY = 1.0;
            translate.Y = 0.0;
            var quickFade = new DoubleAnimation(1.0, GetDuration(60)) { EasingFunction = EaseOut };
            root.BeginAnimation(UIElement.OpacityProperty, quickFade, HandoffBehavior.SnapshotAndReplace);
            return;
        }

        // Only set starting values when coming from fully hidden; if mid-close, reverse seamlessly from current state!
        bool fromRest = root.Opacity <= 0.05;
        if (fromRest)
        {
            scale.ScaleX = 0.965;
            scale.ScaleY = 0.965;
            translate.Y = translateYStart;
            root.Opacity = 0.0;
        }

        var duration = GetDuration(durationMs);
        var opacityAnim = new DoubleAnimation(1.0, GetDuration((int)(durationMs * 0.78))) { EasingFunction = EaseOut };
        var scaleXAnim = new DoubleAnimation(1.0, duration) { EasingFunction = EaseOutCrisp };
        var scaleYAnim = new DoubleAnimation(1.0, duration) { EasingFunction = EaseOutCrisp };
        var translateAnim = new DoubleAnimation(0.0, duration) { EasingFunction = EaseOutCrisp };

        root.BeginAnimation(UIElement.OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim, HandoffBehavior.SnapshotAndReplace);
        translate.BeginAnimation(TranslateTransform.YProperty, translateAnim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Closes Command Space smoothly from current animated state (210ms) and invokes onCompleted.
    /// </summary>
    public static void AnimatePanelClose(UIElement root, Action? onCompleted = null, double translateYEnd = 8.0, int durationMs = DesignTokens.PanelCloseMs)
    {
        EnsureCompositeTransforms(root, out var scale, out var translate, originY: 0.25);
        var duration = GetDuration(durationMs);

        var opacityAnim = new DoubleAnimation(0.0, duration) { EasingFunction = EaseOut };
        if (onCompleted is not null)
        {
            opacityAnim.Completed += (_, _) => onCompleted();
        }

        root.BeginAnimation(UIElement.OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);

        if (!IsReducedMotionActive)
        {
            var scaleXAnim = new DoubleAnimation(0.972, duration) { EasingFunction = EaseOut };
            var scaleYAnim = new DoubleAnimation(0.972, duration) { EasingFunction = EaseOut };
            var translateAnim = new DoubleAnimation(translateYEnd, duration) { EasingFunction = EaseOut };

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim, HandoffBehavior.SnapshotAndReplace);
            translate.BeginAnimation(TranslateTransform.YProperty, translateAnim, HandoffBehavior.SnapshotAndReplace);
        }
    }

    /// <summary>
    /// Smoothly animates opacity from current value.
    /// </summary>
    public static void AnimateOpacity(UIElement element, double toOpacity, int durationMs = DesignTokens.ContentMs, Action? onCompleted = null)
    {
        var anim = new DoubleAnimation(toOpacity, GetDuration(durationMs))
        {
            EasingFunction = EaseOut
        };
        if (onCompleted is not null)
        {
            anim.Completed += (_, _) => onCompleted();
        }
        element.BeginAnimation(UIElement.OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Content cross-transition (Home <-> Search) in 160-240ms.
    /// </summary>
    public static void AnimateContentReveal(UIElement element, double fromY = 6.0, int durationMs = DesignTokens.ContentMs, int delayMs = 0)
    {
        EnsureCompositeTransforms(element, out _, out var translate);

        if (IsReducedMotionActive)
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.Y = 0;
            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1.0, GetDuration(50)), HandoffBehavior.SnapshotAndReplace);
            return;
        }

        var duration = GetDuration(durationMs);
        var delay = TimeSpan.FromMilliseconds(delayMs);

        var opacityAnim = new DoubleAnimation(0.0, 1.0, duration)
        {
            BeginTime = delay,
            EasingFunction = EaseOut
        };
        var translateAnim = new DoubleAnimation(fromY, 0.0, duration)
        {
            BeginTime = delay,
            EasingFunction = EaseOutCrisp
        };

        element.Opacity = 0.0;
        translate.Y = fromY;
        element.BeginAnimation(UIElement.OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
        translate.BeginAnimation(TranslateTransform.YProperty, translateAnim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Staggers a list of child elements (25-40ms apart) on panel open.
    /// </summary>
    public static void AnimateStaggeredRise(IEnumerable<UIElement> elements, int staggerMs = DesignTokens.StaggerMs, int durationMs = DesignTokens.ContentMs, double fromY = 10.0)
    {
        int index = 0;
        foreach (var el in elements)
        {
            int delay = IsReducedMotionActive ? 0 : Math.Min(index * staggerMs, 240);
            AnimateContentReveal(el, fromY, durationMs, delay);
            index++;
        }
    }

    /// <summary>
    /// Smoothly morphs Dynamic Core width & height from current animated values (reversible/interruptible).
    /// </summary>
    public static void AnimateDimension(FrameworkElement target, DependencyProperty prop, double toValue, int durationMs = DesignTokens.CoreMorphMs, bool useSpring = false)
    {
        double current = target.GetValue(prop) is double d && !double.IsNaN(d) ? d : toValue;
        if (Math.Abs(current - toValue) < 0.25)
        {
            target.BeginAnimation(prop, null);
            target.SetValue(prop, toValue);
            return;
        }

        var anim = new DoubleAnimation(toValue, GetDuration(durationMs))
        {
            EasingFunction = useSpring && !IsReducedMotionActive ? SpringGentle : EaseOutCrisp
        };
        target.BeginAnimation(prop, anim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Smoothly animates a tile hover scale + slight vertical lift (100-160ms, reversible from current state).
    /// </summary>
    public static void AnimateTileHover(UIElement tile, double targetScale, double targetY, int durationMs = DesignTokens.HoverMs)
    {
        EnsureCompositeTransforms(tile, out var scale, out var translate, originY: 0.5);

        if (IsReducedMotionActive)
        {
            scale.ScaleX = 1.0;
            scale.ScaleY = 1.0;
            translate.Y = 0.0;
            return;
        }

        var duration = GetDuration(durationMs);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetScale, duration) { EasingFunction = EaseOut }, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetScale, duration) { EasingFunction = EaseOut }, HandoffBehavior.SnapshotAndReplace);
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, duration) { EasingFunction = EaseOut }, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>
    /// Applies subtle pointer parallax (2-3 DIP max) to a secondary TranslateTransform without interfering with open/close transforms.
    /// </summary>
    public static void AnimateParallax(TranslateTransform transform, double targetX, double targetY)
    {
        if (IsReducedMotionActive)
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            transform.X = 0;
            transform.Y = 0;
            return;
        }

        var dur = new Duration(TimeSpan.FromMilliseconds(160));
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, dur) { EasingFunction = EaseOut }, HandoffBehavior.SnapshotAndReplace);
        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, dur) { EasingFunction = EaseOut }, HandoffBehavior.SnapshotAndReplace);
    }

    public static void EnsureCompositeTransforms(UIElement element, out ScaleTransform scale, out TranslateTransform translate, double originY = 0.5)
    {
        if (element.RenderTransform is TransformGroup group &&
            group.Children.Count >= 2 &&
            group.Children[0] is ScaleTransform existingScale &&
            group.Children[1] is TranslateTransform existingTranslate)
        {
            scale = existingScale;
            translate = existingTranslate;
            return;
        }

        element.RenderTransformOrigin = new Point(0.5, originY);
        scale = new ScaleTransform(1.0, 1.0);
        translate = new TranslateTransform(0.0, 0.0);
        var newGroup = new TransformGroup();
        newGroup.Children.Add(scale);
        newGroup.Children.Add(translate);
        element.RenderTransform = newGroup;
    }
}
