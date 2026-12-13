using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;

namespace CenterStage.WPF.Helpers;

/// <summary>Keeps one raised cap under the checked option of a segmented group and glides it between options.</summary>
public static class SegmentedCap
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool),
        typeof(SegmentedCap), new PropertyMetadata(false, EnabledChanged));
    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    private static void EnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is FrameworkElement cap && (bool)e.NewValue) _ = new Tracker(cap);
    }

    /// <summary>Listens only while loaded; the options panel is the cap's sibling inside the same host panel.</summary>
    private sealed class Tracker
    {
        private readonly FrameworkElement _cap;
        private Panel? _options;

        public Tracker(FrameworkElement cap)
        {
            _cap = cap;
            cap.Loaded += (_, _) => Attach();
            cap.Unloaded += (_, _) => Detach();
            if (cap.IsLoaded) Attach();
        }

        private void Attach()
        {
            Detach();
            if (VisualTreeHelper.GetParent(_cap) is not Panel host) return;
            _options = host.Children.OfType<Panel>().FirstOrDefault();
            if (_options is null) return;
            _options.AddHandler(ToggleButton.CheckedEvent, (RoutedEventHandler)Checked);
            _options.AddHandler(ToggleButton.UncheckedEvent, (RoutedEventHandler)Unchecked);
            _options.SizeChanged += Resized;
            foreach (var option in Options()) option.IsEnabledChanged += EnabledChanged;
            Place(animate: false);
        }

        private void Detach()
        {
            if (_options is null) return;
            _options.RemoveHandler(ToggleButton.CheckedEvent, (RoutedEventHandler)Checked);
            _options.RemoveHandler(ToggleButton.UncheckedEvent, (RoutedEventHandler)Unchecked);
            _options.SizeChanged -= Resized;
            foreach (var option in Options()) option.IsEnabledChanged -= EnabledChanged;
            _options = null;
        }

        private IEnumerable<ToggleButton> Options() => _options?.Children.OfType<ToggleButton>() ?? [];
        private void Checked(object sender, RoutedEventArgs e) => Place(animate: true);
        // A radio group unchecks the old option before checking the new one; settle after both.
        private void Unchecked(object sender, RoutedEventArgs e) =>
            _cap.Dispatcher.BeginInvoke(() => Place(animate: false), DispatcherPriority.Loaded);
        private void Resized(object sender, SizeChangedEventArgs e) => Place(animate: false);
        private void EnabledChanged(object sender, DependencyPropertyChangedEventArgs e) => Place(animate: false);

        private void Place(bool animate)
        {
            if (_options is null || VisualTreeHelper.GetParent(_cap) is not UIElement host) return;
            var selected = Options().FirstOrDefault(option => option.IsChecked == true);
            if (selected is null) { _cap.Visibility = Visibility.Hidden; return; }
            if (!selected.IsArrangeValid) _options.UpdateLayout();
            var shown = _cap.Visibility == Visibility.Visible;
            var x = selected.TranslatePoint(new Point(), host).X;
            var old = _cap.Margin.Left;
            _cap.Margin = new Thickness(x, 0, 0, 0);
            _cap.Width = selected.ActualWidth;
            _cap.IsEnabled = selected.IsEnabled;
            _cap.Visibility = Visibility.Visible;
            if (animate && shown) ControlMotion.Slide(_cap, old - x);
        }
    }
}
