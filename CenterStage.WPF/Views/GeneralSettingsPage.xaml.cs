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
        }

        private void PopulateHotkeys()
        {
            HotkeyComboBox.ItemsSource = new[] { "Shift", "Control" };
        }
    }
}
