using System.Windows.Controls;

namespace CenterStage.WPF.Views
{
    /// <summary>
    /// General settings page with behavior, diagnostics, and hotkey configuration
    /// </summary>
    public partial class GeneralSettingsPage : System.Windows.Controls.UserControl
    {
        public GeneralSettingsPage()
        {
            InitializeComponent();
            PopulateHotkeys();
            Unloaded += (_, _) => (DataContext as ViewModels.SettingsViewModel)?.FinishShortcutDrag(true);
        }

        private void ShortcutDragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
        {
            if (DataContext is ViewModels.SettingsViewModel settings) settings.BeginShortcutDrag(sender == timeoutSlider);
        }

        private void ShortcutDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            if (DataContext is ViewModels.SettingsViewModel settings) settings.FinishShortcutDrag(!e.Canceled);
        }

        private void RepairStartup_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (DataContext is ViewModels.SettingsViewModel settings) settings.RepairStartup();
        }

        private void Resume_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (DataContext is ViewModels.SettingsViewModel settings) settings.Resume();
        }

        private void PopulateHotkeys()
        {
            HotkeyComboBox.ItemsSource = new[] { "Shift", "Control" };
        }
    }
}
