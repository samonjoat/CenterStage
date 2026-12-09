using System;
using System.Collections.Specialized;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Data;
using CenterStage.WPF.ViewModels;
using CenterStage.Core.Settings;
using System.Windows.Input;

namespace CenterStage.WPF.Views
{
    /// <summary>
    /// Exclusions page for managing application exclusion list
    /// </summary>
    public partial class ExclusionsPage : System.Windows.Controls.UserControl
    {
        public ExclusionsPage()
        {
            InitializeComponent();
            ExclusionTextBox.TextChanged += (_, _) => RefreshAddButton();
            DataContextChanged += (_, e) =>
            {
                if (e.OldValue is SettingsViewModel oldModel)
                    CollectionChangedEventManager.RemoveHandler(oldModel.ExcludedApplications, ExclusionsChanged);
                if (e.NewValue is SettingsViewModel newModel)
                    CollectionChangedEventManager.AddHandler(newModel.ExcludedApplications, ExclusionsChanged);
                RefreshAddButton();
            };
        }

        private void ExclusionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshAddButton();

        private static bool CanAdd(SettingsViewModel model, string name) => name.Length > 0 &&
            !model.ExcludedApplications.Contains(name, StringComparer.OrdinalIgnoreCase);

        private void RefreshAddButton() => AddButton.IsEnabled = DataContext is SettingsViewModel model &&
            CanAdd(model, ApplicationName.Normalize(ExclusionTextBox.Text));

        private void ExclusionListBox_SizeChanged(object sender, System.Windows.SizeChangedEventArgs e)
        {
            var list = (System.Windows.Controls.ListBox)sender;
            var frame = (Border)list.Parent;
            // Border rounds its own paint, not its child. Contain both the list's
            // background and selected rows without changing layout or row targets.
            list.Clip = new System.Windows.Media.RectangleGeometry(new System.Windows.Rect(e.NewSize),
                Math.Max(0, frame.CornerRadius.TopLeft - frame.BorderThickness.Left),
                Math.Max(0, frame.CornerRadius.TopLeft - frame.BorderThickness.Top));
        }

        private void SearchTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Escape || SearchTextBox.Text.Length == 0) return;
            SearchTextBox.Clear();
            e.Handled = true;
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ExclusionListBox == null || DataContext == null) return;

            var searchText = SearchTextBox.Text.Trim();

            // Get the collection view for filtering
            var view = CollectionViewSource.GetDefaultView(ExclusionListBox.ItemsSource);

            if (view != null)
            {
                if (string.IsNullOrWhiteSpace(searchText))
                {
                    // Clear filter if search is empty
                    view.Filter = null;
                }
                else
                {
                    // Apply filter to show only matching items
                    view.Filter = item =>
                    {
                        if (item is string appName)
                        {
                            return appName.Contains(searchText, StringComparison.OrdinalIgnoreCase);
                        }
                        return false;
                    };
                }
            }
        }

        private void AddExclusion_Click(object sender, System.Windows.RoutedEventArgs e)
            => AddExclusion();

        private void AddExclusion()
        {
            var viewModel = DataContext as SettingsViewModel;
            if (viewModel == null) return;

            var appName = ApplicationName.Normalize(ExclusionTextBox.Text);
            if (CanAdd(viewModel, appName))
            {
                viewModel.AddExclusion(appName);
                if (viewModel.ExcludedApplications.Contains(appName, StringComparer.OrdinalIgnoreCase))
                    ExclusionTextBox.Clear();
            }
        }

        private void ExclusionTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            AddExclusion(); e.Handled = true;
        }

        private void ExclusionListBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Delete || ExclusionListBox.SelectedItem is not string name || DataContext is not SettingsViewModel model) return;
            model.RemoveExclusion(name); e.Handled = true;
        }

        private void RemoveExclusion_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            var viewModel = DataContext as SettingsViewModel;
            if (viewModel == null) return;

            if (ExclusionListBox.SelectedItem is string selectedApp)
            {
                viewModel.RemoveExclusion(selectedApp);
            }
        }
    }
}
