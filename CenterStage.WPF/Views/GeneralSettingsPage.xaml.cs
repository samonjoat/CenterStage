using System.Windows;
using System.Windows.Controls.Primitives;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF.Views;

public partial class GeneralSettingsPage : System.Windows.Controls.UserControl
{
    public GeneralSettingsPage()
    {
        InitializeComponent();
        HotkeyComboBox.ItemsSource = new[] { "Shift", "Control" };
        Unloaded += (_, _) => (DataContext as SettingsViewModel)?.FinishShortcutDrag(true);
    }

    private void ShortcutDragStarted(object sender, DragStartedEventArgs e) =>
        (DataContext as SettingsViewModel)?.BeginShortcutDrag(sender == timeoutSlider);

    private void ShortcutDragCompleted(object sender, DragCompletedEventArgs e) =>
        (DataContext as SettingsViewModel)?.FinishShortcutDrag(!e.Canceled);

    private void RepairStartup_Click(object sender, RoutedEventArgs e) =>
        (DataContext as SettingsViewModel)?.RepairStartup();

    private void Resume_Click(object sender, RoutedEventArgs e) =>
        (DataContext as SettingsViewModel)?.Resume();
}
