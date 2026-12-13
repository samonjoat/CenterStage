using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using CenterStage.WPF.ViewModels;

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

    private void Try_Click(object sender, RoutedEventArgs e)
    {
        DoubleAnimation? Snap(double from) => SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(560))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            }
            : null;

        PreviewOffset.BeginAnimation(TranslateTransform.XProperty, Snap(-38));
        PreviewOffset.BeginAnimation(TranslateTransform.YProperty, Snap(-12));
    }
}
