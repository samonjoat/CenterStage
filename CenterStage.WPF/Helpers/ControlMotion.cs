using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CenterStage.WPF.Helpers;

/// <summary>
/// Short horizontal glides for controls whose layout jumps between two spots (switch knob, segmented cap).
/// Layout moves at once; a render offset then eases from the old spot. Instant when Windows animation effects are off.
/// </summary>
public static class ControlMotion
{
    internal static Func<bool> AnimationsEnabled { get; set; } = () => SystemParameters.ClientAreaAnimation;
    private static readonly Duration Glide = TimeSpan.FromMilliseconds(170);
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Bound to a two-position state; when it flips, the element glides across its parent from the opposite end.</summary>
    public static readonly DependencyProperty AtEndProperty = DependencyProperty.RegisterAttached("AtEnd", typeof(bool),
        typeof(ControlMotion), new PropertyMetadata(false, AtEndChanged));
    public static bool GetAtEnd(DependencyObject target) => (bool)target.GetValue(AtEndProperty);
    public static void SetAtEnd(DependencyObject target, bool value) => target.SetValue(AtEndProperty, value);

    private static void AtEndChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not FrameworkElement element || VisualTreeHelper.GetParent(element) is not FrameworkElement parent) return;
        var travel = parent.ActualWidth - element.Margin.Left - element.Margin.Right - element.ActualWidth;
        Slide(element, (bool)e.NewValue ? -travel : travel);
    }

    /// <summary>Eases the element from <paramref name="from"/> (relative to its new layout spot) to rest, continuing any glide in progress.</summary>
    internal static void Slide(FrameworkElement element, double from)
    {
        if (element.RenderTransform is not TranslateTransform shift || shift.IsFrozen)
            element.RenderTransform = shift = new TranslateTransform();
        from += shift.X;
        if (Math.Abs(from) < 0.01 || !element.IsLoaded || !element.IsVisible || !AnimationsEnabled())
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            return;
        }
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, Glide) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop });
    }
}
