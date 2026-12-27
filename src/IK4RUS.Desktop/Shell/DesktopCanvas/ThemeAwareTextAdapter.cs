using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IK4RUS.Desktop.Shell.DesktopCanvas;

/// <summary>
/// V1.0 Phase 18 visual polish: built-in widget views historically hard-coded <see cref="Brushes.White"/> /
/// <see cref="Brushes.LightGray"/> text, which became unreadable on the Porcelain light theme (found in offscreen
/// visual review, artifacts\v10_phase18_visual_review). This adapter rebinds those exact default brushes to the
/// live theme text resources (PrimaryTextBrush / SecondaryTextBrush) so every theme, light or dark, stays readable.
/// Explicit accent / custom brushes are left untouched.
/// </summary>
public static class ThemeAwareTextAdapter
{
    public const string PrimaryKey = "PrimaryTextBrush";
    public const string SecondaryKey = "SecondaryTextBrush";

    public static void Apply(DependencyObject? root)
    {
        if (root is null) return;
        Visit(root, depth: 0);
    }

    private static void Visit(DependencyObject node, int depth)
    {
        if (depth > 32) return;

        switch (node)
        {
            case TextBlock tb:
                Rebind(tb, TextBlock.ForegroundProperty, tb.ReadLocalValue(TextBlock.ForegroundProperty));
                break;
            case Control c:
                Rebind(c, Control.ForegroundProperty, c.ReadLocalValue(Control.ForegroundProperty));
                break;
        }

        foreach (object child in LogicalTreeHelper.GetChildren(node))
        {
            if (child is DependencyObject d) Visit(d, depth + 1);
        }
    }

    private static void Rebind(FrameworkElement element, DependencyProperty property, object localValue)
    {
        if (ReferenceEquals(localValue, Brushes.White))
            element.SetResourceReference(property, PrimaryKey);
        else if (ReferenceEquals(localValue, Brushes.LightGray))
            element.SetResourceReference(property, SecondaryKey);
    }
}
