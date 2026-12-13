using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using CenterStage.WPF.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CenterStage.WPF.Views;

public partial class GeneralSettingsPage : System.Windows.Controls.UserControl
{
    public GeneralSettingsPage()
    {
        InitializeComponent();
        Unloaded += (_, _) => (DataContext as SettingsViewModel)?.FinishShortcutDrag(true);
    }

    private void ShortcutDragStarted(object sender, DragStartedEventArgs e) =>
        (DataContext as SettingsViewModel)?.BeginShortcutDrag(sender == timeoutSlider);

    private void ShortcutDragCompleted(object sender, DragCompletedEventArgs e) =>
        (DataContext as SettingsViewModel)?.FinishShortcutDrag(!e.Canceled);

    private void RepairStartup_Click(object sender, RoutedEventArgs e) =>
        (DataContext as SettingsViewModel)?.RepairStartup();

    internal Services.DesktopNotifications? Notifications { get; set; } =
        (System.Windows.Application.Current as App)?.ServiceProvider?.GetRequiredService<Services.DesktopNotifications>();

    private void PreviewNotification_Click(object sender, RoutedEventArgs e) =>
        Notifications?.Preview(Window.GetWindow(this));

    private void Try_Click(object sender, RoutedEventArgs e)
    {
        DoubleAnimation? Snap(double from, double to = 0) => SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(650))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            }
            : null;

        PreviewOffset.BeginAnimation(TranslateTransform.XProperty, Snap(-34));
        PreviewOffset.BeginAnimation(TranslateTransform.YProperty, Snap(-13));
        PreviewScale.BeginAnimation(ScaleTransform.ScaleXProperty, Snap(0.86, 1));
        PreviewScale.BeginAnimation(ScaleTransform.ScaleYProperty, Snap(0.86, 1));
        PreviewRotate.BeginAnimation(RotateTransform.AngleProperty, Snap(-5));
    }
}
